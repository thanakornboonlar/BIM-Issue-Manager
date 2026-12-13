using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Attachments;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Bcf;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.Excel;
using BIMIssueManager.AddIn.Infrastructure.Images;
using BIMIssueManager.AddIn.Infrastructure.Reporting;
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
        private const string IssueId = "11111111-1111-1111-1111-111111111111";
        private const string ImageId = "22222222-2222-2222-2222-222222222222";
        private const string Stamp = "2026-01-02T03:04:05.0000000Z";
        private enum Suite { Pure, SQLite, Files, Process }
        private static Suite? _selectedSuite;
        private static int _passed;
        private static int _failed;

        private static int Main(string[] args)
        {
            Loc.EnsureInitialized(new AppSettings());
            if (args.Length == 3 && !string.Equals(args[1], Environment.GetEnvironmentVariable("BIM_REGRESSION_WORKER_ROOT"), StringComparison.Ordinal))
                return 2;
            if (args.Length == 3 && args[0] == "--lock-worker" && new[] { "worker0", "worker1", "worker2", "worker3" }.Contains(args[2])) return LockWorker(args[1], args[2]);
            if (args.Length == 3 && args[0] == "--media-crash") return MediaCrashWorker(args[1], args[2]);
            if (args.Length != 0)
            {
                // Accept both "--suite pure" and the bare "pure" form used by docs/CROSS_SYSTEM_RISK_ROADMAP.md.
                var suiteName = args.Length == 2 && args[0] == "--suite" ? args[1]
                    : args.Length == 1 ? args[0]
                    : null;
                if (suiteName == null || !Enum.GetNames(typeof(Suite)).Contains(suiteName, StringComparer.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("Usage: BIMIssueManager.RegressionTests [[--suite] pure|sqlite|files|process]");
                    return 2;
                }
                _selectedSuite = (Suite)Enum.Parse(typeof(Suite), suiteName, true);
            }
            RunBoundaryTests();
            RunIdentityTests();
            RunRecoveryTests();
            RunSharedStorageTests();
            RunOneDriveSyncTests();
            RunSpatialMetadataTests();
            RunReleaseBugFixTests();
            RunCrossSystemPhase1Tests();
            RunCrossSystemPhase1Round2Tests();
            RunCrossSystemPhase2Round3Tests();
            RunCrossSystemPhase2Round5Tests();
            RunCrossSystemPhase3Tests();
            RunCrossSystemPhase4Tests();
            RunViewpointParityTests();
            RunWave4ParityAndHardeningTests();
            RunCloudDirectSyncTests();
            RunSqlite("Fresh database initializes at v" + IssueDatabase.CurrentSchemaVersion, scope =>
                Equal((long)IssueDatabase.CurrentSchemaVersion, Scalar(scope.Database.DatabasePath, "SELECT Version FROM SchemaInfo")));
            for (var version = 1; version <= IssueDatabase.CurrentSchemaVersion; version++)
            {
                var captured = version;
                RunSqlite("Initialization upgrades v" + captured, scope => TestInitialization(scope, captured));
            }
            foreach (var version in new[] { 8, 10, 16, 17 })
            {
                var captured = version;
                RunFiles("Restore v" + captured + " preserves data and supports current writes",
                    scope => TestRestore(scope, captured));
            }
            foreach (var version in new[] { 8, 16 })
            {
                var captured = version;
                RunSqlite("Failed migration v" + captured + " rolls back every step",
                    scope => TestMigrationRollback(scope, captured));
                RunFiles("Failed restore migration v" + captured + " preserves live files",
                    scope => TestRejectedRestore(scope, captured,
                        "CREATE TABLE Issues_v17 (Sentinel TEXT);", captured));
            }
            RunFiles("Reject manifest/schema mismatch", scope => TestRejectedRestore(scope, 16, "", 17));
            RunFiles("Reject future schema", scope => TestRejectedRestore(scope, 17,
                "UPDATE SchemaInfo SET Version=23;", 23));
            RunFiles("Reject v17 missing snapshots", scope => TestRejectedRestore(scope, 17,
                "DROP TABLE ClashTestSnapshots;", 17));
            RunFiles("Reject v17 missing comments", scope => TestRejectedRestore(scope, 17,
                "DROP TABLE IssueComments;", 17));
            RunFiles("Reject backup missing image", scope => TestRejectedRestore(scope, 17, "", 17, true));
            RunFiles("Post-swap schema failure restores database and attachments",
                scope => TestReplacementRollback(scope, 16, false));
            RunFiles("Post-swap attachment failure restores database and attachments",
                scope => TestReplacementRollback(scope, 17, true));
            RunPure("Issue/clash mapping and protected status matrix", TestStatusMapping);
            RunPure("Legacy status text mapping", () =>
            {
                foreach (var text in new[] { "Resolved", "Approved", "Closed", " resolved " })
                {
                    True(IssueStatusDisplay.TryParseFlexible(text, out var status), text);
                    Equal(IssueStatus.Closed, status);
                }
            });
            RunPure("ActivityReadStateStore tracks peer unread badges and self actors", TestActivityReadStateStore);
            RunPure("TeamActivityForm initializes, paints, and disposes cleanly", TestTeamActivityFormLifecycle);
            RunPure("IssueEditorForm assignee and watchers picker menus survive selection without ObjectDisposedException", TestIssueEditorFormPickerMenus);
            RunPure("SettingsForm renders unclipped Selected, Normal, and Manage Team buttons in EN and TH", TestSettingsFormButtonBounds);
            RunPure("TeamDirectoryService resolves canonical member names, badges, and picker labels", TestTeamDirectoryMemberResolution);
            RunPure("BatchEditForm and TemplateManagerForm Pick buttons render unclipped in EN and TH", TestBatchAndTemplatePickButtonBounds);
            RunPure("ActivityBellButton renders 0, 3, 16, and 99+ states cleanly", TestActivityBellButtonStates);
            RunPure("Revit dock header responsive layout never overlaps across narrow and wide widths", TestDockHeaderResponsiveLayout);
            RunPure("Revit unified + New split-button EN/TH tooltips and IssuePriorityDisplay parsing", TestRevitNewSplitButtonAndPriorityParsing);
            RunPure("ActivityNotificationPopover renders Style B, filters Unread, jumps/opens details, and preselects TeamActivityForm", TestActivityNotificationPopoverStyleB);
            RunPure("Rich UiTheme ToolTip configures 1200ms delay, parses title/body/hint, and measures EN/TH tooltips cleanly", TestRichUiThemeToolTip);
            RunSqlite("ReportBuilderForm PreparedBy Pick button renders unclipped in EN and TH", TestReportBuilderPickButtonBounds);
            RunSqlite("IssueManagerControl Batch Action Bar keeps uniform 28px height and More overflow", TestBatchActionBarResponsiveOverflow);
            RunSqlite("Team activity feed queries creation, status, local comments, and synced comments", TestTeamActivityQueries);
            RunPure("Excel Thai status round-trip and canonical export status", TestExcelThaiStatusRoundTrip);
            RunFiles("Excel export/import round-trips in Thai locale with new v3.2 columns and template custom fields", TestExcelExportRoundTripAndTemplateCustomFields);
            RunPure("Visual Report HTML uses 5-status UiTheme CSS, 5-bar chart, actor fallback, and canonical assignee", TestVisualReportHtmlAlignment);
            RunFiles("BCF 2.1 export writes CameraPose fallback, ElementRefs Selection, DueDate, Level/Location, and CreationAuthor and round-trips", TestBcfExportMetadataAndCameraFallback);
            RunFiles("Meeting Pack excludes Drafts by default, supports English workbook labels, and writes atomically", TestMeetingPackDraftFilterAndAtomicBilingualExport);
            RunFiles("Manual .bimsync export bundles team_directory.json and merges on import", TestManualSyncBundlesTeamDirectoryAndCoordinateMode);
            RunFiles("Excel re-import ignores missing ViewpointReference, marks scoped duplicates, and parses Thai fields + ElementRefs + CreatedBy", TestExcelReimportViewpointAndThaiFields);
            RunFiles("BCF 2.1 import restores Selection into ElementRefs without false warning and accepts bcfzip", TestBcfSelectionImportWithoutFalseWarning);
            RunFiles("Manual .bimsync with zero issue selections still merges bundled team_directory.json", TestManualSyncZeroIssueSelectionStillMergesTeamDirectory);
            RunFiles("CustomFieldXmlService and IssueTemplateService import preserves valid GUIDs, parses Thai priority, and writes atomically", TestCustomFieldAndTemplateXmlImportRoundTrip);
            RunFiles("AppSettings persists NWF reminder, auto-save mode, and draft recovery settings with legacy defaults", TestAppSettingsNwfAutoSaveRoundTrip);
            RunPure("NwfAutoSaveCoordinator enforces .nwf/read-only guards, debounce pause, batch coalescing, and IO lock recovery", TestNwfAutoSaveCoordinatorStateAndGuards);
            RunFiles("IssueDraftStore and IssueEditorForm restore draft cleanly, obey status permissions, and roll back session draft on Cancel", TestIssueDraftStoreAndEditorRecovery);
            RunPure("IssueCardListBox paints pending .nwf badge and View button at normal and ultra-narrow widths in EN/TH", TestIssueCardListBoxNwfPendingRendering);
            RunPure("ClashAutoVerifyService filters Resolved/Approved open clashes, detects verification photos, and respects permissions", TestClashAutoVerifyCandidateFiltering);
            RunFiles("BeforeAfterImageCompareForm toggles Side-by-Side / Wipe mode and enforces Approve permission", TestBeforeAfterImageCompareFormLifecycle);
            RunFiles("Visual Report HTML renders Before/After pair when enabled and falls back cleanly for 1-image issues", TestVisualReportBeforeAfterHtml);
            RunPure("MeetingPresenterForm steps through slides, respects SkipClosed & Status lock, posts minutes, and checks EN/TH keys", TestMeetingPresenterFormAndNewLocKeys);
            RunFiles("IssueKpiAnalytics computes weekly trend/turnaround and MeetingPackExcelService writes Weekly KPI Trend sheet 6", TestWeeklyKpiAnalyticsAndMeetingPackSheet);
            RunFiles("ActionDigestBuilder formats EN/TH digests cleanly and exports per-team Excel workbooks atomically", TestActionDigestAndSplitExcel);
            RunPure("MentionParser detects self @mentions without matching emails and ActivityNotificationPopover renders @Mentions tab", TestMentionParserAndPopoverMentionsTab);
            RunFiles("ClashAutoAssignMatcher matches keyword patterns and TeamDirectoryService syncs autoAssignRules JSON round-trip", TestClashAutoAssignRulesAndTeamDirectorySync);
            RunPure("Part 2 EN/TH localization keys and Dashboard KPI Trend tab initialize and paint cleanly", TestPart2NewLocKeysAndDashboardTrend);
            RunPure("Hybrid Discipline Watcher resolver, permissions, filter matching, tooltip, EN/TH loc, and picker UI", TestHybridDisciplineWatcherResolverAndPermissions);
            RunFiles("Hybrid Discipline Watcher tags round-trip through SQLite and .bimsync without schema migration", TestHybridDisciplineWatcherSqliteAndBimsyncRoundTrip);
            RunFiles("Cross-system Watchers canonicalization, channel isolation, and TeamActivityForm @Mentions filter/badge", TestCrossSystemWatcherChannelIsolationAndActivityMentions);
            RunPure("MeetingPack rollover preserves zero-padding, Undo restores baseline, and EN/TH MeetingPack tooltip keys match", TestMeetingPackRolloverAndLocalizationParity);
            RunFiles("MeetingPack v3.5.0.0 exports AutoFilter, Print-Ready, Native Chart, Before/After photos, Delta, secondary DB watchers & Split by Role", TestMeetingPackOverhaulEndToEnd);
            RunFiles("Schema v21 ImageRole migration, auto-tag Before/After, explicit pin, .bimsync Role sync, Report/MeetingPack & EN/TH tooltips", TestImageRoleAutoTagExplicitPinAndSyncRoundTrip);
            RunFiles("TeamActivityForm Option A+B timeline renders field diffs, bursts, filters, and EN/TH tooltip keys", TestActivityTimelineRedesignOptionAB);
            Console.WriteLine("RESULT: " + _passed + " passed, " + _failed + " failed");
            return _failed == 0 && _passed > 0 ? 0 : 1;
        }

        private static void TestInitialization(Scope scope, int version)
        {
            var fixture = CreateFixture(scope, version);
            File.Copy(fixture, scope.Database.DatabasePath, true);
            scope.Database.Dispose();
            using var reopened = scope.OpenDatabase();
            AssertCurrent(reopened.DatabasePath);
            if (version >= 8)
            {
                Equal(IssueStatus.Closed, reopened.GetAll().Single().Status);
                Equal("Historical issue", reopened.GetAll().Single().Title);
            }
            // Current-schema initialization is idempotent.
            var before = File.ReadAllBytes(reopened.DatabasePath);
            reopened.Dispose();
            using var again = scope.OpenDatabase();
            True(before.SequenceEqual(File.ReadAllBytes(reopened.DatabasePath)), "Idempotent initialization");
        }

        private static void TestRestore(Scope scope, int version)
        {
            SeedLive(scope);
            var fixture = CreateFixture(scope, version);
            var backup = CreateArchive(scope, fixture, version);
            var archiveBefore = File.ReadAllBytes(backup);
            var safety = scope.Backups.RestoreBackup(backup);
            True(File.Exists(safety), "Pre-restore backup exists");
            True(archiveBefore.SequenceEqual(File.ReadAllBytes(backup)), "Source archive unchanged");
            AssertCurrent(scope.Database.DatabasePath);
            var issue = scope.Database.GetAll().Single();
            Equal(Guid.Parse(IssueId), issue.Id);
            Equal("Historical issue", issue.Title);
            Equal(IssueStatus.Closed, issue.Status);
            Equal(1L, issue.IssueNumber);
            Equal("L02", issue.Level);
            Equal("Grid A", issue.Location);
            Equal(1, scope.Database.GetHistory(issue.Id).Count);
            Equal(1, scope.Database.GetIssueImages(issue.Id).Count);
            Equal("fixture image", File.ReadAllText(Path.Combine(
                scope.Database.ImageStorageDirectory, ImageRelativePath())));
            True(!File.Exists(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")),
                "Old attachment tree replaced");
            if (version >= 16)
            {
                Equal("historic comment", scope.Database.GetComments(issue.Id).Single().Body);
                Equal(1L, Scalar(scope.Database.DatabasePath, "SELECT COUNT(*) FROM IssueWatchers"));
                Equal("custom value", Scalar(scope.Database.DatabasePath,
                    "SELECT ValueText FROM IssueCustomFieldValues"));
                Equal(1, scope.Database.GetSavedFilterViews().Count);
                Equal(1, scope.Database.GetSyncHistoryLog().Count);
                Equal(1, scope.Database.GetDeletedIssueTombstones().Count);
                Equal("file bytes", File.ReadAllText(Path.Combine(
                    scope.Database.ImageStorageDirectory, AttachmentRelativePath())));
            }
            Equal(version == 17 ? 1L : 0L, Scalar(scope.Database.DatabasePath,
                "SELECT COUNT(*) FROM ClashTestSnapshots"));
            // Exercise the existing IssueDatabase instance without reopening the form/add-in.
            scope.Database.Add(new Issue("Pending after restore", "", IssueStatus.Pending, IssuePriority.Normal));
            scope.Database.Add(new Issue("Review after restore", "", IssueStatus.InReview, IssuePriority.Normal));
            Equal(3, scope.Database.GetAll().Count);
            Equal(4L, scope.Database.PeekNextIssueNumber());
            Throws<SQLiteException>(() => Execute(scope.Database.DatabasePath,
                "UPDATE Issues SET Status='Resolved';"));
            Throws<SQLiteException>(() => Execute(scope.Database.DatabasePath,
                "UPDATE Issues SET IssueNumber=1;"));
            var roundtrip = Path.Combine(scope.Root, "roundtrip.bimbackup");
            scope.Backups.CreateBackup(roundtrip);
            scope.Backups.RestoreBackup(roundtrip);
            Equal(3, scope.Database.GetAll().Count);
            scope.Backups.RestoreBackup(safety);
            Equal("Live issue", scope.Database.GetAll().Single().Title);
            Equal("live bytes", File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")));
        }

        private static void TestMigrationRollback(Scope scope, int version)
        {
            var fixture = CreateFixture(scope, version);
            Execute(fixture, "CREATE TABLE Issues_v17 (Sentinel TEXT);");
            var before = File.ReadAllBytes(fixture);
            using (var connection = Open(fixture))
                Throws<SQLiteException>(() => IssueDatabaseMigrator.Migrate(connection));
            True(before.SequenceEqual(File.ReadAllBytes(fixture)), "Schema and rows rolled back byte-for-byte");
            Equal((long)version, Scalar(fixture, "SELECT Version FROM SchemaInfo"));
            Equal("Resolved", Scalar(fixture, "SELECT Status FROM Issues"));
        }

        private static void TestRejectedRestore(
            Scope scope, int version, string damageSql, int manifestVersion, bool omitImage = false)
        {
            SeedLive(scope);
            var fixture = CreateFixture(scope, version);
            if (damageSql.Length > 0) Execute(fixture, damageSql);
            var backup = CreateArchive(scope, fixture, manifestVersion, omitImage);
            var before = File.ReadAllBytes(scope.Database.DatabasePath);
            var archiveBefore = File.ReadAllBytes(backup);
            Throws<Exception>(() => scope.Backups.RestoreBackup(backup),
                error => error is SQLiteException || error is InvalidDataException);
            True(before.SequenceEqual(File.ReadAllBytes(scope.Database.DatabasePath)), "Live database unchanged");
            True(archiveBefore.SequenceEqual(File.ReadAllBytes(backup)), "Failed archive unchanged");
            Equal("live bytes", File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")));
            Equal("Live issue", scope.Database.GetAll().Single().Title);
            Equal(0, Directory.GetDirectories(Path.GetDirectoryName(scope.Database.DatabasePath),
                ".bimissue-restore-*").Length);
        }

        private static void TestReplacementRollback(Scope scope, int version, bool omitImage)
        {
            SeedLive(scope);
            var before = File.ReadAllBytes(scope.Database.DatabasePath);
            var directory = Path.Combine(scope.Root, "replacement");
            Directory.CreateDirectory(directory);
            var staged = Path.Combine(directory, "issues.db");
            File.Copy(CreateFixture(scope, version), staged);
            if (omitImage)
                using (var c = Open(staged)) IssueDatabaseMigrator.Migrate(c, scope.Database.Owner);
            var attachments = Path.Combine(directory, "attachments");
            Directory.CreateDirectory(attachments);
            if (!omitImage) WriteFile(Path.Combine(attachments, ImageRelativePath()), "fixture image");
            // Fault injection at the swap boundary: invalid installed schema or missing attachment.
            // Invoke the actual replacement implementation without adding production test hooks.
            var method = typeof(IssueBackupService).GetMethod(
                "ReplaceCurrentData", BindingFlags.Instance | BindingFlags.NonPublic);
            Throws<TargetInvocationException>(() => method.Invoke(scope.Backups,
                new object[] { staged, attachments, directory }),
                error => error.InnerException is InvalidDataException);
            True(before.SequenceEqual(File.ReadAllBytes(scope.Database.DatabasePath)), "Previous database restored");
            Equal("live bytes", File.ReadAllText(Path.Combine(scope.Database.ImageStorageDirectory, "live.txt")));
            Equal("Live issue", scope.Database.GetAll().Single().Title);
        }

        private static void TestStatusMapping()
        {
            var issueStatuses = new[] { IssueStatus.Open, IssueStatus.InProgress,
                IssueStatus.Pending, IssueStatus.InReview, IssueStatus.Closed };
            var clashStatuses = new[] { ClashResultStatus.New, ClashResultStatus.Active,
                ClashResultStatus.Reviewed, ClashResultStatus.Resolved, ClashResultStatus.Approved };
            var pushTargets = new[] { ClashResultStatus.Active, ClashResultStatus.Reviewed,
                ClashResultStatus.Reviewed, ClashResultStatus.Reviewed, ClashResultStatus.Approved };
            // Rows follow issueStatuses, columns follow clashStatuses.
            var equivalent = new[] { "11000", "00100", "00100", "00100", "00011" };
            var protectedPush = new[] { "10100", "11000", "11000", "11000", "11100" };
            for (var i = 0; i < issueStatuses.Length; i++)
            {
                Equal(pushTargets[i], ClashIntegrationService.MapIssueStatusToClashStatus(issueStatuses[i]));
                for (var c = 0; c < clashStatuses.Length; c++)
                {
                    Equal(equivalent[i][c] == '1',
                        ClashIntegrationService.AreStatusesEquivalent(issueStatuses[i], clashStatuses[c]));
                    Equal(protectedPush[i][c] == '1',
                        ClashIntegrationService.ShouldPushIssueStatus(issueStatuses[i], clashStatuses[c], true));
                    Equal((i == 0 && c == 0) || equivalent[i][c] == '0',
                        ClashIntegrationService.ShouldPushIssueStatus(issueStatuses[i], clashStatuses[c], false));
                    var pulled = c < 2 ? IssueStatus.Open : c > 2 ? IssueStatus.Closed
                        : (i >= 1 && i <= 3 ? issueStatuses[i] : IssueStatus.InProgress);
                    Equal(pulled, ClashIntegrationService.MapClashStatusToIssueStatus(clashStatuses[c], issueStatuses[i]));
                }
            }
        }

        private static void TestActivityReadStateStore()
        {
            var tempFile = Path.Combine(Path.GetTempPath(), "bim_act_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var baseline = DateTime.UtcNow.AddDays(-2);
                var store = new ActivityReadStateStore("test_hash", tempFile, baseline);
                var issueA = Guid.NewGuid();
                var issueB = Guid.NewGuid();
                var now = DateTime.UtcNow;
                var selfTokens = new[] { "Thanakorn Boonlar", "Best_Ball-ROG" };

                var items = new[]
                {
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = issueA, Kind = TeamActivityKind.Created, Actor = "Somchai", OccurredAtUtc = now.AddMinutes(-10) },
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = issueA, Kind = TeamActivityKind.StatusChanged, Actor = "Wichai", OccurredAtUtc = now.AddMinutes(-5) },
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = issueB, Kind = TeamActivityKind.CommentAdded, Actor = "Suda", OccurredAtUtc = now.AddMinutes(-4) },
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = issueB, Kind = TeamActivityKind.StatusChanged, Actor = "Thanakorn Boonlar", OccurredAtUtc = now.AddMinutes(-2) }
                };

                Equal(3, store.CountUnread(items, selfTokens));
                Equal(IssueUnreadBadgeKind.NewIssue, store.GetIssueBadge(issueA, items, selfTokens));
                Equal(IssueUnreadBadgeKind.CommentAdded, store.GetIssueBadge(issueB, items, selfTokens));

                True(store.MarkActivityRead(items[0]), "Marking Created read changes state");
                Equal(IssueUnreadBadgeKind.StatusUpdated, store.GetIssueBadge(issueA, items, selfTokens));
                Equal(2, store.CountUnread(items, selfTokens));

                True(store.MarkIssueRead(issueA), "Marking issueA read clears remaining unread on issueA");
                Equal(IssueUnreadBadgeKind.None, store.GetIssueBadge(issueA, items, selfTokens));
                Equal(1, store.CountUnread(items, selfTokens));

                var reloaded = new ActivityReadStateStore("test_hash", tempFile, baseline);
                Equal(1, reloaded.CountUnread(items, selfTokens));

                reloaded.MarkAllRead(items, null);
                Equal(0, reloaded.CountUnread(items, selfTokens));
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        private static void TestTeamActivityFormLifecycle()
        {
            var tempFile = Path.Combine(Path.GetTempPath(), "bim_act_form_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var store = new ActivityReadStateStore("test_form", tempFile, DateTime.UtcNow.AddDays(-2));
                var issue = new Issue(
                    Guid.NewGuid(),
                    "Test Pipe Clash",
                    "Description",
                    IssueStatus.InReview,
                    IssuePriority.High,
                    "Wichai",
                    DateTime.UtcNow.AddHours(-1),
                    DateTime.UtcNow.AddMinutes(-5),
                    createdBy: "Somchai",
                    updatedBy: "Wichai");
                issue.AssignIssueNumber(42);

                var clashIssue = new Issue(
                    Guid.NewGuid(),
                    "Clash83",
                    "Clash Test: MEP vs STR",
                    IssueStatus.Open,
                    IssuePriority.Normal,
                    "Thanakorn",
                    DateTime.UtcNow.AddMinutes(-2),
                    DateTime.UtcNow.AddMinutes(-2),
                    sourceType: IssueSourceType.Clash,
                    sourceReference: "ClashGroup/test/group",
                    createdBy: "Thanakorn",
                    updatedBy: "Thanakorn");
                clashIssue.AssignIssueNumber(1);
                var clashCreatedAt = DateTime.UtcNow.AddMinutes(-2);

                var activities = new[]
                {
                    // 4 rapid setup steps from creating 1 Clash issue -> must collapse into 1 Created card!
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = clashIssue.Id, IssueNumber = 1, IssueDisplayId = clashIssue.DisplayId, IssueTitle = clashIssue.Title, CurrentStatus = clashIssue.Status, CurrentPriority = clashIssue.Priority, Kind = TeamActivityKind.Updated, Actor = "Thanakorn", OccurredAtUtc = clashCreatedAt.AddSeconds(3), ChangedFieldsSummary = "Clash import" },
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = clashIssue.Id, IssueNumber = 1, IssueDisplayId = clashIssue.DisplayId, IssueTitle = clashIssue.Title, CurrentStatus = clashIssue.Status, CurrentPriority = clashIssue.Priority, Kind = TeamActivityKind.Updated, Actor = "Thanakorn", OccurredAtUtc = clashCreatedAt.AddSeconds(2), ChangedFieldsSummary = "ViewpointReference" },
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = clashIssue.Id, IssueNumber = 1, IssueDisplayId = clashIssue.DisplayId, IssueTitle = clashIssue.Title, CurrentStatus = clashIssue.Status, CurrentPriority = clashIssue.Priority, Kind = TeamActivityKind.Updated, Actor = "Thanakorn", OccurredAtUtc = clashCreatedAt.AddSeconds(1), ChangedFieldsSummary = "Images" },
                    new TeamActivityItem { ActivityId = Guid.NewGuid(), IssueId = clashIssue.Id, IssueNumber = 1, IssueDisplayId = clashIssue.DisplayId, IssueTitle = clashIssue.Title, CurrentStatus = clashIssue.Status, CurrentPriority = clashIssue.Priority, Kind = TeamActivityKind.Created, Actor = "Thanakorn", OccurredAtUtc = clashCreatedAt, NewStatus = "Open" },
                    new TeamActivityItem
                    {
                        ActivityId = Guid.NewGuid(),
                        IssueId = issue.Id,
                        IssueNumber = 42,
                        IssueDisplayId = issue.DisplayId,
                        IssueTitle = issue.Title,
                        CurrentStatus = issue.Status,
                        CurrentPriority = issue.Priority,
                        Kind = TeamActivityKind.StatusChanged,
                        Actor = "Wichai",
                        OccurredAtUtc = DateTime.UtcNow.AddMinutes(-5),
                        PreviousStatus = "Open",
                        NewStatus = "InReview"
                    },
                    new TeamActivityItem
                    {
                        ActivityId = Guid.NewGuid(),
                        IssueId = issue.Id,
                        IssueNumber = 42,
                        IssueDisplayId = issue.DisplayId,
                        IssueTitle = issue.Title,
                        CurrentStatus = issue.Status,
                        CurrentPriority = issue.Priority,
                        Kind = TeamActivityKind.Created,
                        Actor = "Somchai",
                        OccurredAtUtc = DateTime.UtcNow.AddHours(-1),
                        NewStatus = "Open"
                    }
                };

                Equal(2, store.CountUnreadIssues(activities, new[] { "BestBall" }));

                Exception threadError = null;
                var thread = new System.Threading.Thread(() =>
                {
                    var previewPngPath = Path.Combine(Path.GetTempPath(), $"bim-activity-preview-{Guid.NewGuid():N}.png");
                    try
                    {
                        using (var hiRes = new System.Drawing.Bitmap(1280, 720))
                        {
                            hiRes.Save(previewPngPath, System.Drawing.Imaging.ImageFormat.Png);
                        }

                        using var tinyThumb = new System.Drawing.Bitmap(64, 48);
                        using var form = new TeamActivityForm(
                            activities,
                            new[] { clashIssue, issue },
                            store,
                            new[] { "BestBall" },
                            _ => tinyThumb,
                            id => id == clashIssue.Id ? previewPngPath : null);
                        Equal(2, form.VisibleCardCount);
                        Equal(TeamActivityKind.Created, form.GetVisibleCardPrimaryKind(0));
                        Equal(4, form.GetVisibleCardTimelineCount(0));
                        Equal(TeamActivityKind.StatusChanged, form.GetVisibleCardPrimaryKind(1));
                        Equal(2, form.GetVisibleCardTimelineCount(1));
                        Equal(960, form.PreviewImageSize.Width);
                        Equal(540, form.PreviewImageSize.Height);
                        form.Show();
                        System.Windows.Forms.Application.DoEvents();
                        using var bmp = new System.Drawing.Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
                        var secondCard = form.GetFeedCardBoundsOnForm(1);
                        True(secondCard.Width > 100 && secondCard.Height > 40, "Second activity card has valid bounds");
                        var darkInkPixels = 0;
                        var xStart = Math.Max(0, secondCard.X + 60);
                        var xEnd = Math.Min(bmp.Width, secondCard.X + 240);
                        var yStart = Math.Max(0, secondCard.Y + 30);
                        var yEnd = Math.Min(bmp.Height, secondCard.Y + 62);
                        for (var py = yStart; py < yEnd; py++)
                        {
                            for (var px = xStart; px < xEnd; px++)
                            {
                                var c = bmp.GetPixel(px, py);
                                if (c.R < 150 && c.G < 150 && c.B < 180)
                                {
                                    darkInkPixels++;
                                }
                            }
                        }
                        True(darkInkPixels > 0, "Second activity card renders dark text pixels (TextRenderer local coords)");
                        form.Height = 460;
                        System.Windows.Forms.Application.DoEvents();
                        True(form.PreviewTimelineBoxHeight >= 56, "Timeline box preserves readable height instead of squishing");
                        True(form.IsPreviewVerticalScrollVisible, "Preview pane activates vertical scroller when window height shrinks");
                        form.Close();
                    }
                    catch (Exception ex)
                    {
                        threadError = ex;
                    }
                    finally
                    {
                        try
                        {
                            if (File.Exists(previewPngPath)) File.Delete(previewPngPath);
                        }
                        catch
                        {
                        }
                    }
                });
                thread.SetApartmentState(System.Threading.ApartmentState.STA);
                thread.Start();
                True(thread.Join(TimeSpan.FromSeconds(15)), "STA form render thread completed in time");
                if (threadError != null)
                {
                    throw new Exception("TeamActivityForm failed: " + threadError, threadError);
                }
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        private static void TestIssueEditorFormPickerMenus()
        {
            var draft = new Issue(
                "Clash Test L02",
                "Pipe hits beam",
                IssueStatus.Open,
                IssuePriority.Normal,
                assignee: null,
                sourceType: IssueSourceType.Clash,
                sourceReference: "clash:test:item");

            Exception threadError = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    using var form = new IssueEditorForm(
                        draft,
                        true,
                        "test_clash_model.nwd",
                        null,
                        null,
                        null,
                        null,
                        null,
                        null,
                        null,
                        new[] { "BestBall", "Wichai" });
                    form.Show();
                    System.Windows.Forms.Application.DoEvents();

                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var pickAssigneeBtn = (System.Windows.Forms.Button)typeof(IssueEditorForm).GetField("_pickAssigneeButton", flags).GetValue(form);
                    var assigneeBox = (System.Windows.Forms.TextBox)typeof(IssueEditorForm).GetField("_assigneeTextBox", flags).GetValue(form);
                    var pickWatchersBtn = (System.Windows.Forms.Button)typeof(IssueEditorForm).GetField("_pickWatchersButton", flags).GetValue(form);
                    var watchersBox = (System.Windows.Forms.TextBox)typeof(IssueEditorForm).GetField("_watchersTextBox", flags).GetValue(form);

                    pickAssigneeBtn.PerformClick();
                    System.Windows.Forms.Application.DoEvents();
                    var assigneeMenu = (System.Windows.Forms.ContextMenuStrip)typeof(IssueEditorForm).GetField("_assigneePickerMenu", flags).GetValue(form);
                    True(assigneeMenu != null && !assigneeMenu.IsDisposed, "Assignee picker menu created");
                    assigneeMenu.Items[0].PerformClick();
                    System.Windows.Forms.Application.DoEvents();
                    True(!assigneeMenu.IsDisposed, "Assignee picker menu must stay undisposed after item click/close");
                    True(!string.IsNullOrWhiteSpace(assigneeBox.Text), "Assignee selected");

                    // Reopen second time to ensure reuse works cleanly
                    pickAssigneeBtn.PerformClick();
                    System.Windows.Forms.Application.DoEvents();
                    assigneeMenu.Close();
                    System.Windows.Forms.Application.DoEvents();
                    True(!assigneeMenu.IsDisposed, "Assignee picker menu remains valid after manual close");

                    pickWatchersBtn.PerformClick();
                    System.Windows.Forms.Application.DoEvents();
                    var watchersMenu = (System.Windows.Forms.ContextMenuStrip)typeof(IssueEditorForm).GetField("_watchersPickerMenu", flags).GetValue(form);
                    True(watchersMenu != null && !watchersMenu.IsDisposed, "Watchers picker menu created");
                    watchersMenu.Items[0].PerformClick();
                    System.Windows.Forms.Application.DoEvents();
                    True(!watchersMenu.IsDisposed, "Watchers picker menu must stay undisposed after item click/close");
                    True(!string.IsNullOrWhiteSpace(watchersBox.Text), "Watcher selected");

                    form.Close();
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            True(thread.Join(TimeSpan.FromSeconds(15)), "STA IssueEditorForm picker test completed in time");
            if (threadError != null)
            {
                throw new Exception("IssueEditorForm picker menu failed: " + threadError, threadError);
            }
        }

        private static void TestTeamActivityQueries(Scope scope)
        {
            var db = scope.Database;
            var issue = new Issue(
                Guid.NewGuid(),
                "MEP Clash L02",
                "Pipe hits beam",
                IssueStatus.Open,
                IssuePriority.High,
                "Wichai",
                DateTime.UtcNow.AddMinutes(-30),
                DateTime.UtcNow.AddMinutes(-30),
                createdBy: "Somchai",
                updatedBy: "Somchai");
            db.Add(issue);

            issue.Update("MEP Clash L02", "Pipe hits beam", IssueStatus.InReview, IssuePriority.High, "Wichai", null, "L02", "Grid B", "");
            db.Update(issue, null, "Wichai");

            db.AddComment(issue.Id, "Adjusted pipe elevation -150mm", "Wichai");

            var syncedComment = new IssueComment(
                Guid.NewGuid(),
                issue.Id,
                "Suda",
                "Reviewed in Revit",
                DateTime.UtcNow);
            True(db.ImportCommentFromSync(syncedComment), "Synced comment imported");

            var feed = db.GetRecentTeamActivity(50);
            True(feed.Any(a => a.IssueId == issue.Id && a.Kind == TeamActivityKind.Created && a.Actor == "Somchai"), "Created entry found");
            True(feed.Any(a => a.IssueId == issue.Id && a.Kind == TeamActivityKind.StatusChanged && a.Actor == "Wichai" && a.NewStatus == "InReview"), "StatusChanged entry found");
            Equal(1, feed.Count(a => a.IssueId == issue.Id && a.Kind == TeamActivityKind.CommentAdded && a.CommentBody == "Adjusted pipe elevation -150mm"));
            Equal(1, feed.Count(a => a.IssueId == issue.Id && a.Kind == TeamActivityKind.CommentAdded && a.Actor == "Suda" && a.CommentBody == "Reviewed in Revit"));

            var latestMap = db.GetLatestActivityByIssue(feed);
            True(latestMap.TryGetValue(issue.Id, out var latest), "Latest summary exists");
            Equal(TeamActivityKind.CommentAdded, latest.Kind);
            Equal("Suda", latest.Actor);
        }

        private static void TestSettingsFormButtonBounds()
        {
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                var savedSettings = BIMIssueManager.AddIn.Presentation.Localization.Loc.GetCurrentSettings().Clone();
                try
                {
                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var langSettings = savedSettings.Clone();
                        langSettings.Language = lang;
                        BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(langSettings, persist: false);

                        using var form = new SettingsForm(initialTabIndex: 2);
                        form.Show();
                        System.Windows.Forms.Application.DoEvents();

                        var selBtn = form.PinPreviewSelectedButtonForTest;
                        var normBtn = form.PinPreviewNormalButtonForTest;
                        True(selBtn != null && selBtn.Parent != null, "Selected button exists (" + lang + ")");
                        True(selBtn.Left >= 0 && selBtn.Right <= selBtn.Parent.ClientSize.Width,
                            $"Selected button unclipped in parent ({lang}): Left={selBtn.Left}, Right={selBtn.Right}, ParentW={selBtn.Parent.ClientSize.Width}");
                        True(normBtn.Left >= 0 && normBtn.Right <= normBtn.Parent.ClientSize.Width,
                            $"Normal button unclipped in parent ({lang}): Left={normBtn.Left}, Right={normBtn.Right}, ParentW={normBtn.Parent.ClientSize.Width}");

                        var selTextW = System.Windows.Forms.TextRenderer.MeasureText(
                            selBtn.Text,
                            selBtn.Font,
                            new System.Drawing.Size(int.MaxValue, int.MaxValue),
                            System.Windows.Forms.TextFormatFlags.NoPrefix).Width;
                        True(selBtn.ClientSize.Width >= selTextW,
                            $"Selected button text fits ({lang}): TextW={selTextW}, ClientW={selBtn.ClientSize.Width}");

                        // Switch to General tab (index 0) and verify Date / NWF / Draft controls are unclipped
                        form.MainTabControlForTest.SelectedIndex = 0;
                        System.Windows.Forms.Application.DoEvents();

                        var greg = form.GregorianRadioForTest;
                        var be = form.ThaiBeRadioForTest;
                        var draftChk = form.AutoSaveEditorDraftCheckBoxForTest;
                        var nwfModeCombo = form.AutoSaveNwfModeComboBoxForTest;
                        foreach (var ctrl in new System.Windows.Forms.Control[] { greg, be, draftChk, nwfModeCombo })
                        {
                            True(ctrl != null && ctrl.Parent != null, "General tab control exists (" + lang + ")");
                            True(ctrl.Left >= 0 && ctrl.Right <= ctrl.Parent.ClientSize.Width,
                                $"General control '{ctrl.Name}' fits horizontally ({lang}): Right={ctrl.Right}, ParentW={ctrl.Parent.ClientSize.Width}");
                            True(ctrl.Top >= 0 && ctrl.Bottom <= ctrl.Parent.ClientSize.Height,
                                $"General control '{ctrl.Name}' fits vertically ({lang}): Bottom={ctrl.Bottom}, ParentH={ctrl.Parent.ClientSize.Height}");
                        }

                        var gregTextH = System.Windows.Forms.TextRenderer.MeasureText(
                            greg.Text,
                            greg.Font,
                            new System.Drawing.Size(int.MaxValue, int.MaxValue),
                            System.Windows.Forms.TextFormatFlags.NoPrefix).Height;
                        True(greg.Height >= gregTextH, $"Gregorian radio not vertically clipped ({lang}): Height={greg.Height}, TextH={gregTextH}");

                        var draftTextH = System.Windows.Forms.TextRenderer.MeasureText(
                            draftChk.Text,
                            draftChk.Font,
                            new System.Drawing.Size(int.MaxValue, int.MaxValue),
                            System.Windows.Forms.TextFormatFlags.NoPrefix).Height;
                        True(draftChk.Height >= draftTextH, $"Draft checkbox not vertically clipped ({lang}): Height={draftChk.Height}, TextH={draftTextH}");

                        // Switch to Identity & Team tab (index 3)
                        form.MainTabControlForTest.SelectedIndex = 3;
                        System.Windows.Forms.Application.DoEvents();

                        var winUserBox = form.WinUserTextBoxForTest;
                        True(winUserBox != null && winUserBox.ReadOnly && !winUserBox.Enabled && !winUserBox.TabStop,
                            "Windows User TextBox is strictly locked/read-only (" + lang + ")");
                        Equal(TeamDirectoryService.GetCurrentWindowsUser(), winUserBox.Text);

                        var mgrBtn = form.ManageTeamButtonForTest;
                        True(mgrBtn != null && mgrBtn.Parent != null && !mgrBtn.UseMnemonic, "Manage Team button exists with UseMnemonic=false (" + lang + ")");
                        True(mgrBtn.Left >= 0 && mgrBtn.Right <= mgrBtn.Parent.ClientSize.Width,
                            $"Manage Team button unclipped in parent ({lang}): Left={mgrBtn.Left}, Right={mgrBtn.Right}, ParentW={mgrBtn.Parent.ClientSize.Width}");

                        var mgrTextW = System.Windows.Forms.TextRenderer.MeasureText(
                            mgrBtn.Text,
                            mgrBtn.Font,
                            new System.Drawing.Size(int.MaxValue, int.MaxValue),
                            System.Windows.Forms.TextFormatFlags.NoPrefix).Width;
                        True(mgrBtn.ClientSize.Width >= mgrTextW,
                            $"Manage Team button text fits ({lang}): TextW={mgrTextW}, ClientW={mgrBtn.ClientSize.Width}");

                        form.Close();
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(savedSettings, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (threadError != null)
            {
                throw new Exception("SettingsForm button bounds test failed: " + threadError.Message, threadError);
            }
        }

        private static void TestTeamDirectoryMemberResolution()
        {
            var members = new[]
            {
                new TeamMemberEntry
                {
                    DisplayName = "Thanakorn Boonlar",
                    Email = "thanakbo@cn-thai.co.th",
                    Role = "BIM Coordinator",
                    DisciplineCode = "BIM",
                    WindowsUser = "BEST_BALL\\Best_Ball-ROG"
                },
                new TeamMemberEntry
                {
                    DisplayName = "Wichai MEP",
                    Email = "wichai@cn-thai.co.th",
                    Role = "MEP Engineer",
                    DisciplineCode = "MEP",
                    WindowsUser = "WORKSTATION\\wichai"
                }
            };

            Equal("Thanakorn Boonlar", BIMIssueManager.AddIn.Infrastructure.Sync.TeamDirectoryService.ResolveCanonicalMemberName(members, "BEST_BALL\\Best_Ball-ROG", out var m1));
            True(m1 != null && m1.DisciplineCode == "BIM", "Resolved by full Windows user");

            Equal("Wichai MEP", BIMIssueManager.AddIn.Infrastructure.Sync.TeamDirectoryService.ResolveCanonicalMemberName(members, "wichai", out var m2));
            True(m2 != null && m2.DisciplineCode == "MEP", "Resolved by short Windows user");

            Equal("Wichai MEP", BIMIssueManager.AddIn.Infrastructure.Sync.TeamDirectoryService.ResolveCanonicalMemberName(members, "WICHAI@CN-THAI.CO.TH", out var m3));
            True(m3 != null, "Resolved case-insensitively by email");

            Equal("External Guest", BIMIssueManager.AddIn.Infrastructure.Sync.TeamDirectoryService.ResolveCanonicalMemberName(members, "External Guest", out var m4));
            True(m4 == null, "Unknown token falls back cleanly");

            Equal("Thanakorn Boonlar [BIM]", BIMIssueManager.AddIn.Infrastructure.Sync.TeamDirectoryService.FormatMemberCompactBadge(m1, "Thanakorn Boonlar"));
            True(BIMIssueManager.AddIn.Infrastructure.Sync.TeamDirectoryService.FormatMemberPickerLabel(m1).Contains("[BIM]"), "Picker label includes code");
        }

        private static void TestBatchAndTemplatePickButtonBounds()
        {
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                var savedSettings = BIMIssueManager.AddIn.Presentation.Localization.Loc.GetCurrentSettings().Clone();
                try
                {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var sampleIssue = new Issue("Test Clash", "Desc", IssueStatus.Open, IssuePriority.Normal, "Wichai");
                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var langSettings = savedSettings.Clone();
                        langSettings.Language = lang;
                        BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(langSettings, persist: false);

                        using (var batch = new BatchEditForm(new[] { sampleIssue }, new[] { "Wichai", "Suda" }))
                        {
                            batch.Show();
                            System.Windows.Forms.Application.DoEvents();
                            True(typeof(BatchEditForm).GetField("_pickAssigneeButton", flags) == null, "BatchEdit has no redundant Assignee Pick button");
                            var watchersBox = (System.Windows.Forms.TextBox)typeof(BatchEditForm).GetField("_addWatchersTextBox", flags).GetValue(batch);
                            var pickWatchers = (System.Windows.Forms.Button)typeof(BatchEditForm).GetField("_pickWatchersButton", flags).GetValue(batch);
                            Equal(lang == AppLanguage.Thai ? "เลือกผู้ติดตาม" : "Pick Watchers", pickWatchers.Text);
                            AssertButtonUnclipped(pickWatchers, "BatchEdit PickWatchers (" + lang + ")");
                            Equal(watchersBox.Height, pickWatchers.Height);
                            Equal(watchersBox.Top, pickWatchers.Top);
                            batch.Close();
                        }

                        using (var tpl = new TemplateManagerForm(new[] { "Wichai", "Suda" }))
                        {
                            tpl.Show();
                            System.Windows.Forms.Application.DoEvents();
                            var assigneeBox = (System.Windows.Forms.TextBox)typeof(TemplateManagerForm).GetField("_assigneeTextBox", flags).GetValue(tpl);
                            var watchersBox = (System.Windows.Forms.TextBox)typeof(TemplateManagerForm).GetField("_watchersTextBox", flags).GetValue(tpl);
                            var pickAssignee = (System.Windows.Forms.Button)typeof(TemplateManagerForm).GetField("_pickAssigneeButton", flags).GetValue(tpl);
                            var pickWatchers = (System.Windows.Forms.Button)typeof(TemplateManagerForm).GetField("_pickWatchersButton", flags).GetValue(tpl);
                            Equal(lang == AppLanguage.Thai ? "เลือก..." : "Pick...", pickAssignee.Text);
                            Equal(lang == AppLanguage.Thai ? "เลือก..." : "Pick...", pickWatchers.Text);
                            AssertButtonUnclipped(pickAssignee, "Template PickAssignee (" + lang + ")");
                            AssertButtonUnclipped(pickWatchers, "Template PickWatchers (" + lang + ")");
                            Equal(assigneeBox.Height, pickAssignee.Height);
                            Equal(watchersBox.Height, pickWatchers.Height);
                            tpl.Close();
                        }
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(savedSettings, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(20)), "Batch & Template picker bounds STA thread completed in time");
            if (threadError != null)
            {
                throw new Exception("Batch & Template Pick bounds test failed: " + threadError.Message, threadError);
            }
        }

        private static void TestReportBuilderPickButtonBounds(Scope scope)
        {
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                var savedSettings = BIMIssueManager.AddIn.Presentation.Localization.Loc.GetCurrentSettings().Clone();
                try
                {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var issues = new System.Collections.Generic.List<Issue>
                    {
                        new Issue("Sample Report Issue", "Body", IssueStatus.Open, IssuePriority.High, "Wichai")
                    };
                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var langSettings = savedSettings.Clone();
                        langSettings.Language = lang;
                        BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(langSettings, persist: false);

                        using var reportForm = new ReportBuilderForm(
                            scope.Database,
                            null,
                            null,
                            Array.Empty<CustomFieldDefinition>(),
                            "Model.nwd",
                            issues,
                            Array.Empty<Issue>(),
                            issues);
                        reportForm.Show();
                        System.Windows.Forms.Application.DoEvents();

                        var preparedByBox = (System.Windows.Forms.TextBox)typeof(ReportBuilderForm).GetField("_preparedByTextBox", flags).GetValue(reportForm);
                        var pickPreparedBy = (System.Windows.Forms.Button)typeof(ReportBuilderForm).GetField("_pickPreparedByButton", flags).GetValue(reportForm);
                        Equal(lang == AppLanguage.Thai ? "เลือก..." : "Pick...", pickPreparedBy.Text);
                        AssertButtonUnclipped(pickPreparedBy, "ReportBuilder PickPreparedBy (" + lang + ")");
                        Equal(preparedByBox.Height, pickPreparedBy.Height);
                        reportForm.Close();
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(savedSettings, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(20)), "ReportBuilder picker bounds STA thread completed in time");
            if (threadError != null)
            {
                throw new Exception("ReportBuilder Pick bounds test failed: " + threadError.Message, threadError);
            }
        }

        private static void TestBatchActionBarResponsiveOverflow(Scope scope)
        {
            var i1 = new Issue("Issue 1", "Body", IssueStatus.Open, IssuePriority.Normal, "Wichai");
            var i2 = new Issue("Issue 2", "Body", IssueStatus.Open, IssuePriority.High, "Suda");
            scope.Database.Add(i1);
            scope.Database.Add(i2);

            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                var savedSettings = BIMIssueManager.AddIn.Presentation.Localization.Loc.GetCurrentSettings().Clone();
                try
                {
                    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var langSettings = savedSettings.Clone();
                        langSettings.Language = lang;
                        BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(langSettings, persist: false);

                        using var host = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(390, 620) };
                        using var ctrl = new IssueManagerControl(scope.Database, "test-model.nwf", scope.ModelKey)
                        {
                            Dock = System.Windows.Forms.DockStyle.Fill
                        };
                        host.Controls.Add(ctrl);
                        host.Show();
                        System.Windows.Forms.Application.DoEvents();

                        var checkedIds = (System.Collections.Generic.HashSet<Guid>)typeof(IssueManagerControl).GetField("_checkedIssueIds", flags).GetValue(ctrl);
                        checkedIds.Add(i1.Id);
                        checkedIds.Add(i2.Id);
                        typeof(IssueManagerControl).GetMethod("UpdateBatchBarState", flags).Invoke(ctrl, null);
                        System.Windows.Forms.Application.DoEvents();

                        var batchBar = (System.Windows.Forms.Panel)typeof(IssueManagerControl).GetField("_batchActionBar", flags).GetValue(ctrl);
                        var countBadge = (System.Windows.Forms.Label)typeof(IssueManagerControl).GetField("_batchCountBadge", flags).GetValue(ctrl);
                        var editBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_batchEditButton", flags).GetValue(ctrl);
                        var publishBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_batchPublishButton", flags).GetValue(ctrl);
                        var reportBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_batchReportButton", flags).GetValue(ctrl);
                        var deleteBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_batchDeleteButton", flags).GetValue(ctrl);
                        var clearBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_batchClearButton", flags).GetValue(ctrl);
                        var moreBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_batchMoreButton", flags).GetValue(ctrl);

                        True(batchBar.Visible, "Batch bar visible when issues checked (" + lang + ")");
                        Equal(28, countBadge.Height);
                        Equal(28, editBtn.Height);
                        Equal(countBadge.Top, editBtn.Top);
                        True(moreBtn.Visible, "More button visible at narrow 390px width (" + lang + ")");
                        Equal(28, moreBtn.Height);
                        Equal(countBadge.Top, moreBtn.Top);
                        True(batchBar.Height <= 46, $"Batch bar stays single-row at 390px ({lang}): Height={batchBar.Height}");

                        moreBtn.PerformClick();
                        System.Windows.Forms.Application.DoEvents();
                        var moreMenu = (System.Windows.Forms.ContextMenuStrip)typeof(IssueManagerControl).GetField("_batchMoreMenu", flags).GetValue(ctrl);
                        True(moreMenu != null && !moreMenu.IsDisposed && moreMenu.Items.Count > 0, "Batch More menu populated (" + lang + ")");
                        moreMenu.Close();

                        // Expand to wide 820px and verify all buttons fit with More hidden
                        host.ClientSize = new System.Drawing.Size(820, 620);
                        System.Windows.Forms.Application.DoEvents();
                        True(!moreBtn.Visible, "More button hidden at wide 820px (" + lang + ")");
                        foreach (var btn in new[] { editBtn, publishBtn, reportBtn, deleteBtn, clearBtn })
                        {
                            True(btn.Visible, btn.Text + " visible at 820px (" + lang + ")");
                            Equal(28, btn.Height);
                            Equal(countBadge.Top, btn.Top);
                        }

                        var bellBtn = (ActivityBellButton)typeof(IssueManagerControl).GetField("_activityBellButton", flags).GetValue(ctrl);
                        var langBtn = (System.Windows.Forms.Button)typeof(IssueManagerControl).GetField("_languageToggleButton", flags).GetValue(ctrl);
                        True(typeof(IssueManagerControl).GetField("_activityButton", flags) == null, "Legacy toolbar _activityButton removed");
                        True(bellBtn != null && bellBtn.Visible && bellBtn.Parent == langBtn.Parent, "Header activity bell shares header container with EN/TH button (" + lang + ")");
                        True(bellBtn.Right <= langBtn.Left, $"Bell placed to left of language toggle ({lang}): BellRight={bellBtn.Right}, LangLeft={langBtn.Left}");
                        True(bellBtn.Top >= 0 && bellBtn.Bottom <= bellBtn.Parent.ClientSize.Height, $"Bell fits vertically inside header ({lang})");

                        host.Close();
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(savedSettings, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(25)), "Batch Action Bar STA test completed in time");
            if (threadError != null)
            {
                throw new Exception("Batch Action Bar overflow test failed: " + threadError.Message, threadError);
            }
        }

        private static void TestActivityBellButtonStates()
        {
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    using var host = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(120, 50) };
                    using var bell = new ActivityBellButton { Location = new System.Drawing.Point(10, 4) };
                    host.Controls.Add(bell);
                    host.Show();

                    var cases = new[]
                    {
                        (Count: 0, Text: "", ExpectedWidth: 30),
                        (Count: 3, Text: "3", ExpectedWidth: 34),
                        (Count: 16, Text: "16", ExpectedWidth: 36),
                        (Count: 120, Text: "99+", ExpectedWidth: 40)
                    };

                    foreach (var c in cases)
                    {
                        bell.SetUnreadCount(c.Count);
                        System.Windows.Forms.Application.DoEvents();
                        Equal(Math.Max(0, c.Count), bell.UnreadCount);
                        Equal(c.Text, bell.BadgeText);
                        Equal(c.ExpectedWidth, bell.Width);
                        Equal(30, bell.Height);
                        using var bmp = new System.Drawing.Bitmap(bell.Width, bell.Height);
                        bell.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bell.Width, bell.Height));
                    }

                    host.Close();
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(15)), "ActivityBellButton STA test completed in time");
            if (threadError != null)
            {
                throw new Exception("ActivityBellButton states test failed: " + threadError.Message, threadError);
            }
        }

        private static void TestDockHeaderResponsiveLayout()
        {
            Equal("TB", DockHeaderLayoutMath.ExtractCompactInitials("Thanakorn Boonlar", "a@b.com"));
            Equal("BE", DockHeaderLayoutMath.ExtractCompactInitials("BestBall", "a@b.com"));
            Equal("สจ", DockHeaderLayoutMath.ExtractCompactInitials("สมชาย ใจดี", ""));
            Equal("AS", DockHeaderLayoutMath.ExtractCompactInitials("", "alice.smith@example.com"));

            static void AssertRowNonOverlapping(int width, params (string Name, HeaderItemBounds Bounds)[] items)
            {
                HeaderItemBounds? prev = null;
                string prevName = null;
                foreach (var (name, bounds) in items)
                {
                    if (!bounds.Visible)
                    {
                        continue;
                    }

                    True(bounds.X >= 0, $"{name}.X >= 0 at w={width} (got {bounds.X})");
                    True(bounds.Width > 0, $"{name}.Width > 0 at w={width} (got {bounds.Width})");
                    True(bounds.Right <= width, $"{name}.Right <= {width} (got {bounds.Right})");
                    if (prev.HasValue)
                    {
                        True(prev.Value.Right <= bounds.X, $"{prevName}.Right ({prev.Value.Right}) <= {name}.X ({bounds.X}) at w={width}");
                    }

                    prev = bounds;
                    prevName = name;
                }
            }

            foreach (var width in new[] { 220, 260, 280, 320, 340, 420, 580 })
            {
                foreach (var bellW in new[] { 30, 40 })
                {
                    var top = DockHeaderLayoutMath.ComputeTopRow(
                        width: width,
                        brandMarkWidth: 20,
                        brandNaturalWidth: 72,
                        bellWidth: bellW,
                        accountFullWidth: 130,
                        accountCompactWidth: 48,
                        langWidth: 34);
                    AssertRowNonOverlapping(
                        width,
                        ("BrandMark", top.BrandMark),
                        ("BrandLabel", top.BrandLabel),
                        ("ActivityBell", top.ActivityBell),
                        ("AccountButton", top.AccountButton),
                        ("LanguageToggle", top.LanguageToggle));
                }

                foreach (var syncW in new[] { 135, 220 })
                {
                    var status = DockHeaderLayoutMath.ComputeStatusRow(
                        width: width,
                        coordNaturalWidth: 64,
                        hasCoord: true,
                        syncNaturalWidth: syncW,
                        hasSync: true);
                    AssertRowNonOverlapping(
                        width,
                        ("DocName", status.DocName),
                        ("CoordBadge", status.CoordBadge),
                        ("SyncBadge", status.SyncBadge));
                }
            }

            var topAt340 = DockHeaderLayoutMath.ComputeTopRow(340, 20, 72, 30, 130, 48, 34);
            Equal(false, topAt340.UseCompactAccount);
            True(topAt340.BrandLabel.Visible, "BrandLabel should be visible at 340px");

            var topAt280 = DockHeaderLayoutMath.ComputeTopRow(280, 20, 72, 34, 135, 48, 34);
            Equal(true, topAt280.UseCompactAccount);

            var statusAt340 = DockHeaderLayoutMath.ComputeStatusRow(340, 64, true, 135, true);
            True(statusAt340.DocName.Visible && statusAt340.CoordBadge.Visible && statusAt340.SyncBadge.Visible, "All 3 status items should be visible at 340px");
            True(statusAt340.DocName.Width >= 100, $"Expected DocName.Width >= 100 at 340px, got {statusAt340.DocName.Width}");

            var statusAt280Long = DockHeaderLayoutMath.ComputeStatusRow(280, 64, true, 220, true);
            True(statusAt280Long.SyncBadge.Visible, "SyncBadge stays visible at 280px");
            True(statusAt280Long.DocName.Visible && statusAt280Long.DocName.Width >= 56, $"Expected DocName.Width >= 56 at 280px, got {statusAt280Long.DocName.Width}");

            Exception pillError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    using var pill = new PillLabel();
                    pill.SetPill("กำลังซิงก์ Cloud Sync...", UiTheme.BrandDark, UiTheme.BrandSoft);
                    var natural = pill.NaturalWidth;
                    True(natural > 80, $"Expected PillLabel.NaturalWidth > 80, got {natural}");
                    pill.Width = 72;
                    Equal(natural, pill.NaturalWidth);
                    Equal(72, pill.Width);
                }
                catch (Exception ex)
                {
                    pillError = ex;
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(10)), "PillLabel NaturalWidth STA test completed in time");
            if (pillError != null)
            {
                throw new Exception("PillLabel NaturalWidth test failed: " + pillError.Message, pillError);
            }
        }

        private static void TestRevitNewSplitButtonAndPriorityParsing()
        {
            True(IssuePriorityDisplay.TryParseFlexible("low", out var pLow) && pLow == IssuePriority.Low, "EN Low");
            True(IssuePriorityDisplay.TryParseFlexible("Normal", out var pNorm) && pNorm == IssuePriority.Normal, "EN Normal");
            True(IssuePriorityDisplay.TryParseFlexible("HIGH", out var pHigh) && pHigh == IssuePriority.High, "EN High");
            True(IssuePriorityDisplay.TryParseFlexible("Critical", out var pCrit) && pCrit == IssuePriority.Critical, "EN Critical");
            True(IssuePriorityDisplay.TryParseFlexible("ต่ำ", out var pThLow) && pThLow == IssuePriority.Low, "TH Low");
            True(IssuePriorityDisplay.TryParseFlexible("ปกติ", out var pThNorm) && pThNorm == IssuePriority.Normal, "TH Normal");
            True(IssuePriorityDisplay.TryParseFlexible("สูง", out var pThHigh) && pThHigh == IssuePriority.High, "TH High");
            True(IssuePriorityDisplay.TryParseFlexible("วิกฤต", out var pThCrit) && pThCrit == IssuePriority.Critical, "TH Critical");
            True(!IssuePriorityDisplay.TryParseFlexible("not-a-priority", out _), "Invalid priority rejected");

            var templates = BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.LoadAll();
            True(templates != null && templates.Count > 0, "IssueTemplateService.LoadAll returns starter templates");

            var savedSettings = new AppSettings { Language = Loc.CurrentLanguage };
            Exception uiError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    var tipKeys = new[]
                    {
                        "RevitNew.ButtonTip",
                        "Tip.RevitNew.Dropdown",
                        "Tip.RevitNew.MenuPickPin",
                        "Tip.RevitNew.MenuFromSelection",
                        "Tip.RevitNew.MenuDirectForm",
                        "Tip.RevitNew.MenuFromTemplate",
                        "Tip.RevitNew.MenuManageTemplates",
                        "Tip.RevitNew.PickAssignee",
                        "Tip.RevitNew.PickWatchers",
                        "Tip.RevitNew.AddPhoto",
                        "Tip.RevitNew.Markup",
                        "Tip.RevitNew.RemovePhoto",
                        "Tip.RevitNew.AddAttachment",
                        "Tip.RevitNew.OpenAttachment",
                        "Tip.RevitNew.RemoveAttachment",
                        "Tip.RevitNew.Cancel",
                        "Tip.RevitNew.Create",
                        "Tip.Revit.DocName"
                    };
                    var plainKeys = new[]
                    {
                        "Common.Cancel",
                        "RevitNew.MenuPickPin",
                        "RevitNew.MenuFromSelection",
                        "RevitNew.MenuDirectForm",
                        "RevitNew.PickPinStatusPrompt",
                        "RevitNew.PickedPinNote",
                        "RevitNew.DirectFormNote",
                        "RevitNew.TabCustomFieldsOnly",
                        "RevitNew.TabCustomFieldsCount",
                        "RevitNew.AddPhotoButton",
                        "RevitNew.MarkupButton",
                        "RevitNew.OpenAttachButton",
                        "Menu.New.FromTemplate",
                        "Menu.New.ManageTemplates"
                    };

                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        Loc.ApplySettings(new AppSettings { Language = lang }, persist: false);
                        foreach (var key in plainKeys)
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && !string.Equals(val, key, StringComparison.Ordinal),
                                $"Plain key {key} missing for {lang}");
                        }

                        foreach (var key in tipKeys)
                        {
                            var raw = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(raw) && !string.Equals(raw, key, StringComparison.Ordinal),
                                $"Tip key {key} missing for {lang}");
                            UiTheme.ParseRichToolTipText(raw, out var title, out var body, out _);
                            True(!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(body),
                                $"Tip key {key} must have Title + Description for {lang}");
                            var size = UiTheme.MeasureRichToolTipSize(raw);
                            True(size.Width >= 90 && size.Width <= 330, $"Tip key {key} width out of bounds: {size.Width}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    uiError = ex;
                }
                finally
                {
                    Loc.ApplySettings(savedSettings, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(15)), "Revit + New split-button localization STA test completed");
            if (uiError != null)
            {
                throw new Exception("Revit + New split-button test failed: " + uiError.Message, uiError);
            }
        }

        private static void TestActivityNotificationPopoverStyleB()
        {
            var tempFile = Path.Combine(Path.GetTempPath(), "bim_pop_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var store = new BIMIssueManager.AddIn.Infrastructure.Activity.ActivityReadStateStore(
                    "pop-test",
                    tempFile,
                    DateTime.UtcNow.AddDays(-5));

                var issue1 = new Issue("Pipe collision L02", "Clash desc", IssueStatus.Open, IssuePriority.Critical);
                var issue2 = new Issue("Beam penetration L03", "Beam desc", IssueStatus.InProgress, IssuePriority.Normal);
                var issue3 = new Issue("Earlier resolved", "Old desc", IssueStatus.Closed, IssuePriority.Low);

                var act1 = new BIMIssueManager.AddIn.Domain.TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue1.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue1.Title,
                    CurrentStatus = IssueStatus.Open,
                    CurrentPriority = IssuePriority.Critical,
                    Kind = BIMIssueManager.AddIn.Domain.TeamActivityKind.Created,
                    Actor = "Peer Alice",
                    OccurredAtUtc = DateTime.UtcNow.AddMinutes(-10)
                };
                var act2 = new BIMIssueManager.AddIn.Domain.TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue2.Id,
                    IssueNumber = 2,
                    IssueDisplayId = "ISSUE-002",
                    IssueTitle = issue2.Title,
                    CurrentStatus = IssueStatus.InProgress,
                    CurrentPriority = IssuePriority.Normal,
                    Kind = BIMIssueManager.AddIn.Domain.TeamActivityKind.CommentAdded,
                    Actor = "Peer Bob",
                    CommentBody = "Updated alignment per Rev.04",
                    OccurredAtUtc = DateTime.UtcNow.AddHours(-1)
                };
                var act3 = new BIMIssueManager.AddIn.Domain.TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue3.Id,
                    IssueNumber = 3,
                    IssueDisplayId = "ISSUE-003",
                    IssueTitle = issue3.Title,
                    CurrentStatus = IssueStatus.Closed,
                    CurrentPriority = IssuePriority.Low,
                    Kind = BIMIssueManager.AddIn.Domain.TeamActivityKind.StatusChanged,
                    Actor = "Current Me",
                    PreviousStatus = "Open",
                    NewStatus = "Closed",
                    OccurredAtUtc = DateTime.UtcNow.AddHours(-5)
                };

                var activities = new[] { act1, act2, act3 };
                var issues = new[] { issue1, issue2, issue3 };
                var selfTokens = new[] { "Current Me" };

                Exception threadError = null;
                var sta = new System.Threading.Thread(() =>
                {
                    var savedSettings = BIMIssueManager.AddIn.Presentation.Localization.Loc.GetCurrentSettings().Clone();
                    try
                    {
                        foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                        {
                            var langSettings = savedSettings.Clone();
                            langSettings.Language = lang;
                            BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(langSettings, persist: false);

                            using var bell = new ActivityBellButton();
                            bell.SetPopoverOpen(true);
                            True(bell.IsPopoverOpen, "Bell IsPopoverOpen=true");
                            bell.SetUnreadCount(2);
                            using (var bellBmp = new System.Drawing.Bitmap(bell.Width, bell.Height))
                            {
                                bell.DrawToBitmap(bellBmp, new System.Drawing.Rectangle(0, 0, bell.Width, bell.Height));
                            }
                            bell.SetPopoverOpen(false);
                            True(!bell.IsPopoverOpen, "Bell IsPopoverOpen=false");

                            using var host = new System.Windows.Forms.Form { ClientSize = new System.Drawing.Size(420, 500) };
                            using var pop = new ActivityNotificationPopoverControl { Location = new System.Drawing.Point(8, 8) };
                            Guid? jumpedId = null;
                            Guid? openedDetailId = null;
                            var footerOpened = false;
                            pop.JumpToIssueRequested += id => jumpedId = id;
                            pop.OpenCenterRequested += id =>
                            {
                                if (id.HasValue) openedDetailId = id;
                                else footerOpened = true;
                            };

                            host.Controls.Add(pop);
                            host.Show();
                            pop.Bind(activities, issues, store, selfTokens);
                            System.Windows.Forms.Application.DoEvents();

                            Equal(3, pop.VisibleCardCount);
                            Equal(2, pop.UnreadCardCount);
                            using (var bmp = new System.Drawing.Bitmap(pop.Width, pop.Height))
                            {
                                pop.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, pop.Width, pop.Height));
                            }

                            pop.SimulateSelectTab(unreadOnly: true);
                            System.Windows.Forms.Application.DoEvents();
                            True(pop.IsUnreadTabActive, "Unread tab active (" + lang + ")");
                            Equal(2, pop.VisibleCardCount);

                            // Clicking Details pill on second unread item must open TeamActivityForm at issue2 without jumping
                            True(pop.SimulateClickCard(1, clickDetailsPill: true), "Clicked Details pill (" + lang + ")");
                            Equal(issue2.Id, openedDetailId);
                            True(!jumpedId.HasValue, "Details pill should not trigger dock jump");

                            // Verify TeamActivityForm honors initialSelectedIssueId
                            using (var centerForm = new TeamActivityForm(
                                activities,
                                issues,
                                store,
                                selfTokens,
                                _ => null,
                                initialSelectedIssueId: openedDetailId))
                            {
                                Equal(issue2.Id, centerForm.SelectedIssueIdInFeed);
                            }

                            // Verify row click jumps to issue1 and marks it read
                            pop.SimulateSelectTab(unreadOnly: false);
                            System.Windows.Forms.Application.DoEvents();
                            True(pop.SimulateClickCard(0, clickDetailsPill: false), "Clicked row (" + lang + ")");
                            Equal(issue1.Id, jumpedId);

                            // Footer Open Center triggers OpenCenterRequested(null)
                            pop.SimulateClickFooterOpenCenter();
                            True(footerOpened, "Footer opened Team Activity Center");

                            pop.SimulateMarkAllRead();
                            Equal(0, pop.UnreadCardCount);

                            host.Close();
                            // Reset store read state for next language iteration
                            if (File.Exists(tempFile)) File.Delete(tempFile);
                            store = new BIMIssueManager.AddIn.Infrastructure.Activity.ActivityReadStateStore(
                                "pop-test",
                                tempFile,
                                DateTime.UtcNow.AddDays(-5));
                        }
                    }
                    catch (Exception ex)
                    {
                        threadError = ex;
                    }
                    finally
                    {
                        BIMIssueManager.AddIn.Presentation.Localization.Loc.ApplySettings(savedSettings, persist: false);
                    }
                });
                sta.SetApartmentState(System.Threading.ApartmentState.STA);
                sta.Start();
                True(sta.Join(TimeSpan.FromSeconds(25)), "Notification popover STA test completed in time");
                if (threadError != null)
                {
                    throw new Exception("Notification popover Style B test failed: " + threadError.Message, threadError);
                }
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        private static void TestRichUiThemeToolTip()
        {
            var savedSettings = new AppSettings { Language = Loc.CurrentLanguage };
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    using (var tip = new System.Windows.Forms.ToolTip())
                    {
                        UiTheme.ConfigureRichToolTip(tip);
                        UiTheme.ConfigureRichToolTip(tip); // idempotency check
                        True(tip.OwnerDraw, "Rich ToolTip enables OwnerDraw");
                        Equal(1200, tip.InitialDelay);
                        Equal(360, tip.ReshowDelay);
                        Equal(8000, tip.AutoPopDelay);
                        True(tip.ShowAlways, "Rich ToolTip sets ShowAlways");
                    }

                    UiTheme.ParseRichToolTipText("Single line tip", out var t1, out var b1, out var h1);
                    Equal(string.Empty, t1);
                    Equal("Single line tip", b1);
                    Equal(string.Empty, h1);

                    UiTheme.ParseRichToolTipText("Title Line\nDescription body", out var t2, out var b2, out var h2);
                    Equal("Title Line", t2);
                    Equal("Description body", b2);
                    Equal(string.Empty, h2);

                    UiTheme.ParseRichToolTipText("Zoom 3D\nSwitch to BIM Issue View.\n💡 Double-click card also zooms", out var t3, out var b3, out var h3);
                    Equal("Zoom 3D", t3);
                    Equal("Switch to BIM Issue View.", b3);
                    Equal("💡 Double-click card also zooms", h3);

                    var keys = new[]
                    {
                        "Tip.Refresh", "Tip.ResetFilters", "Tip.ViewMenu", "Tip.HighlightClash", "Tip.IsolateClash",
                        "Tip.NewIssue", "Tip.SetPin", "Tip.StatusPill", "Tip.PriorityPill", "Tip.MoreFilters",
                        "Tip.ToolbarMore", "Tip.ToolbarTools", "Tip.SavedViewsMore", "Tip.DetailsMore",
                        "Tip.RevitElements", "Tip.ToolbarActivity", "Tip.Import", "Tip.Export", "Tip.Dashboard",
                        "Tip.SaveView", "Tip.SearchBox", "Tip.FilterStatus", "Tip.FilterPriority", "Tip.FilterAssignee",
                        "Tip.FilterDue", "Tip.FilterSource", "Tip.FilterType", "Tip.FilterRootCause",
                        "Tip.FilterVisibility", "Tip.FilterWatchers", "Tip.Attachments", "Tip.PostComment",
                        "Tip.BatchEdit", "Tip.BatchPublish", "Tip.BatchReport", "Tip.BatchDelete", "Tip.BatchClear",
                        "Tip.BatchMore", "Tip.Revit.CoordBadge", "Tip.Revit.SyncBadge", "Tip.Revit.SyncNow",
                        "Tip.Revit.OneDriveFolder", "Tip.Revit.Pushpins", "Tip.Revit.PickPin", "Tip.Revit.Settings",
                        "Tip.Revit.ToolbarMore", "Tip.Revit.ConnectBanner", "Tip.Revit.QuickAll", "Tip.Revit.QuickMine",
                        "Tip.Revit.QuickWatching", "Tip.Revit.QuickOpen", "Tip.Revit.QuickReview", "Tip.Revit.QuickMore",
                        "Tip.Revit.Search", "Tip.Revit.ClearSearch", "Tip.Revit.StatusFilter", "Tip.Revit.PriorityFilter",
                        "Tip.Revit.SourceFilter", "Tip.Revit.StatusPill", "Tip.Revit.PriorityPill", "Tip.Revit.Zoom3D",
                        "Tip.Revit.SectionBox", "Tip.Revit.SectionBoxDrop", "Tip.Revit.SelectElements",
                        "Tip.Revit.Capture3D", "Tip.Revit.Photos", "Tip.Revit.Attachments", "Tip.Revit.CopyIds",
                        "Tip.Revit.History", "Tip.Revit.ActionMore", "Tip.Revit.ReplyBox", "Tip.Revit.AttachPhoto",
                        "Tip.Revit.SendReply", "Header.LangToggleTooltip"
                    };

                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        Loc.ApplySettings(new AppSettings { Language = lang }, persist: false);
                        Equal(lang == AppLanguage.Thai ? "TH" : "EN", Loc.ShortLanguageCode);
                        foreach (var key in keys)
                        {
                            var value = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(value) && !string.Equals(value, key, StringComparison.Ordinal),
                                $"Key {key} resolved for {lang}");
                            var size = UiTheme.MeasureRichToolTipSize(value);
                            True(size.Width >= 90 && size.Width <= 330,
                                $"Key {key} ({lang}) width in bounds: {size.Width}");
                            True(size.Height >= 28 && size.Height <= 240,
                                $"Key {key} ({lang}) height in bounds: {size.Height}");
                        }

                        var unreadTip = Loc.Format("Tip.ActivityBellUnread", 5);
                        True(unreadTip.Contains("5"), $"Unread tip contains count ({lang})");
                        var unreadSize = UiTheme.MeasureRichToolTipSize(unreadTip);
                        True(unreadSize.Width >= 90 && unreadSize.Height >= 28, $"Unread tip measured ({lang})");
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    Loc.ApplySettings(savedSettings, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            True(sta.Join(TimeSpan.FromSeconds(20)), "Rich UiTheme ToolTip STA test completed in time");
            if (threadError != null)
            {
                throw new Exception("Rich UiTheme ToolTip test failed: " + threadError.Message, threadError);
            }
        }

        private static void TestExcelThaiStatusRoundTrip()
        {
            var saved = Loc.GetCurrentSettings();
            try
            {
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.Thai }, persist: false);
                Equal("Open", IssueStatusDisplay.GetCanonicalName(IssueStatus.Open));
                Equal("In Progress", IssueStatusDisplay.GetCanonicalName(IssueStatus.InProgress));
                Equal("Pending", IssueStatusDisplay.GetCanonicalName(IssueStatus.Pending));
                Equal("In Review", IssueStatusDisplay.GetCanonicalName(IssueStatus.InReview));
                Equal("Closed", IssueStatusDisplay.GetCanonicalName(IssueStatus.Closed));

                foreach (IssueStatus st in Enum.GetValues(typeof(IssueStatus)))
                {
                    var thText = IssueStatusDisplay.GetDisplayName(st);
                    True(IssueStatusDisplay.TryParseFlexible(thText, out var parsedFromTh), "Parsed Thai status: " + thText);
                    Equal(st, parsedFromTh);

                    var canonicalText = IssueStatusDisplay.GetCanonicalName(st);
                    True(IssueStatusDisplay.TryParseFlexible(canonicalText, out var parsedFromEn), "Parsed canonical status: " + canonicalText);
                    Equal(st, parsedFromEn);
                }
            }
            finally
            {
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestExcelExportRoundTripAndTemplateCustomFields(Scope scope)
        {
            var saved = Loc.GetCurrentSettings();
            try
            {
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.Thai, UserDisplayName = "Somchai S." }, persist: false);
                var cfZone = new CustomFieldDefinition { Id = Guid.NewGuid(), Name = "Zone", FieldType = CustomFieldType.Text, IsActive = true, DisplayOrder = 1 };
                var cfMap = new Dictionary<Guid, string> { [cfZone.Id] = "B1" };
                var issue = new Issue(
                    "Export Pipe Clash",
                    "HVAC duct crosses beam",
                    IssueStatus.InReview,
                    IssuePriority.High,
                    "Somchai S.",
                    IssueSourceType.Manual,
                    null,
                    null,
                    DateTime.Today.AddDays(5),
                    "Level 03",
                    "Grid B4",
                    "Clearance / Space",
                    null,
                    null,
                    null,
                    "Clash",
                    "Routing",
                    DateTime.Today,
                    true,
                    new[] { "Wipa P." },
                    cfMap,
                    CoordinateSystemMode.Shared,
                    null,
                    null,
                    null,
                    null,
                    new[] { new IssueElementRef { Role = "Primary", RevitElementId = 445566, RevitUniqueId = "uid-445566" } },
                    createdBy: "Creator A",
                    updatedBy: "Updater B");
                var latestComments = new Dictionary<Guid, string> { [issue.Id] = "Alice: Checked in model" };
                var excel = new IssueExcelService();
                var xlsxPath = Path.Combine(scope.Root, "roundtrip.xlsx");
                excel.Export(
                    new[] { issue },
                    new Dictionary<Guid, byte[]>(),
                    xlsxPath,
                    ExcelImageExportMode.FloatingInCell,
                    new[] { cfZone },
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    latestComments);

                using (var archive = ZipFile.OpenRead(xlsxPath))
                using (var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml").Open()))
                {
                    var xml = reader.ReadToEnd();
                    True(xml.Contains("In Review"), "Exported canonical English status In Review under Thai UI");
                    True(xml.Contains("Revit Element IDs"), "Exported Revit Element IDs header");
                    True(xml.Contains("445566"), "Exported formatted Element ID");
                    True(xml.Contains("Created by"), "Exported Created by header");
                    True(xml.Contains("Creator A"), "Exported Creator A value");
                    True(xml.Contains("Latest comment"), "Exported Latest comment header");
                    True(xml.Contains("Alice: Checked in model"), "Exported latest comment value");
                }

                var preview = excel.ReadImportPreview(xlsxPath, Array.Empty<Issue>(), new[] { cfZone });
                Equal(1, preview.Count);
                True(preview[0].IsImportable, "Thai-locale exported Excel row is importable without error: " + preview[0].Details);
                Equal(IssueStatus.InReview, preview[0].Issue.Status);
                Equal("B1", preview[0].Issue.GetCustomFieldValue(cfZone.Id));

                var templatePath = Path.Combine(scope.Root, "template.xlsx");
                excel.ExportTemplate(templatePath, new[] { cfZone });
                using (var archive = ZipFile.OpenRead(templatePath))
                using (var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml").Open()))
                {
                    var xml = reader.ReadToEnd();
                    True(xml.Contains("CF: Zone"), "ExportTemplate includes active Custom Field header");
                }
            }
            finally
            {
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestVisualReportHtmlAlignment()
        {
            var saved = Loc.GetCurrentSettings();
            try
            {
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English, UserDisplayName = "Nadia K." }, persist: false);
                var items = new List<ReportIssueItem>
                {
                    new ReportIssueItem(
                        new Issue("Open item", null, IssueStatus.Open, IssuePriority.Normal, "somchai", createdBy: "Nadia K.", elementRefs: new[] { new IssueElementRef { RevitElementId = 90123 } }),
                        null, null, null, null, "Somchai S. [MEP]"),
                    new ReportIssueItem(new Issue("InProg item", null, IssueStatus.InProgress), null, null, null, null),
                    new ReportIssueItem(new Issue("Pending item", null, IssueStatus.Pending), null, null, null, null),
                    new ReportIssueItem(new Issue("InReview item", null, IssueStatus.InReview), null, null, null, null),
                    new ReportIssueItem(new Issue("Closed item", null, IssueStatus.Closed, closedBy: "Approver Z"), null, null, null, null)
                };
                var html = IssueReportHtmlBuilder.BuildHtml(
                    new ReportOptions { ProjectName = "Tower A" },
                    new ReportDataSet(items));

                True(html.Contains(".st-Open { background: #E6F6F9; color: #0E7490; }"), "HTML CSS Open matches UiTheme");
                True(html.Contains(".st-Pending { background: #E7F6EC; color: #15803D; }"), "HTML CSS Pending matches UiTheme");
                True(html.Contains(".st-InReview { background: #FEF9C3; color: #9A6700; }"), "HTML CSS InReview matches UiTheme");
                True(html.Contains("Pending (1)"), "5-bar SVG includes Pending bar");
                True(html.Contains("In Review (1)"), "5-bar SVG includes In Review bar");
                True(html.Contains("Nadia K."), "PreparedBy falls back to Loc.ResolveActorName()");
                True(html.Contains("Somchai S. [MEP]"), "HTML uses canonical AssigneeDisplay");
                True(html.Contains("90123"), "HTML card shows Revit Element ID");
            }
            finally
            {
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestBcfExportMetadataAndCameraFallback(Scope scope)
        {
            var due = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);
            var issue = new Issue(
                "Revit Beam Penetration",
                "Check slab opening",
                IssueStatus.InProgress,
                IssuePriority.Critical,
                "Wipa P.",
                IssueSourceType.Manual,
                null,
                null,
                due,
                "Level 02",
                "Zone North",
                cameraPose: new IssueCameraPose
                {
                    PosX = 10, PosY = 20, PosZ = 5,
                    DirX = 0, DirY = 1, DirZ = 0,
                    UpX = 0, UpY = 0, UpZ = 1,
                    IsPerspective = true,
                    FieldOfViewDegrees = 50
                },
                elementRefs: new[] { new IssueElementRef { Role = "Primary", RevitUniqueId = "revit-uid-777", RevitElementId = 777 } },
                createdBy: "Alice",
                updatedBy: "Bob");

            var images = new IssueImageService(scope.Database);
            var bcfPath = Path.Combine(scope.Root, "camera-fallback.bcf");
            var bcf = new BcfService();
            bcf.Export(
                new[] { issue },
                bcfPath,
                null,
                images,
                out var topics,
                out var viewpoints,
                out var snapshots,
                out var skipped,
                null);

            Equal(1, topics);
            Equal(1, viewpoints);
            Equal(0, snapshots);
            Equal(0, skipped);

            using (var archive = ZipFile.OpenRead(bcfPath))
            {
                var topicFolder = issue.Id.ToString("D");
                using (var markupReader = new StreamReader(archive.GetEntry(topicFolder + "/markup.bcf").Open()))
                {
                    var markupXml = markupReader.ReadToEnd();
                    True(markupXml.Contains("<CreationAuthor>Alice</CreationAuthor>"), "BCF markup writes CreatedBy");
                    True(markupXml.Contains("<ModifiedAuthor>Bob</ModifiedAuthor>"), "BCF markup writes UpdatedBy");
                    True(markupXml.Contains("<DueDate>2026-12-15T"), "BCF markup writes DueDate");
                    True(markupXml.Contains("<Labels>Level: Level 02</Labels>"), "BCF markup writes Level label");
                    True(markupXml.Contains("<Labels>Location: Zone North</Labels>"), "BCF markup writes Location label");
                }

                var vpEntry = archive.Entries.Single(e => e.FullName.EndsWith(".bcfv", StringComparison.OrdinalIgnoreCase));
                using (var vpReader = new StreamReader(vpEntry.Open()))
                {
                    var vpXml = vpReader.ReadToEnd();
                    True(vpXml.Contains("<Selection>"), "BCF viewpoint writes Selection");
                    True(vpXml.Contains("AuthoringToolId=\"revit-uid-777\""), "BCF viewpoint writes ElementRef AuthoringToolId");
                    True(vpXml.Contains("<PerspectiveCamera>"), "BCF viewpoint falls back to IssueCameraPose");
                }
            }

            var preview = bcf.ReadImportPreview(bcfPath, Array.Empty<Issue>()).Single();
            Equal("Level 02", preview.Issue.Level);
            Equal("Zone North", preview.Issue.Location);
            Equal(new DateTime(2026, 12, 15), preview.Issue.DueDate.Value.Date);
            Equal("Alice", preview.Issue.CreatedBy);
            Equal("Bob", preview.Issue.UpdatedBy);
        }

        private static void TestMeetingPackDraftFilterAndAtomicBilingualExport(Scope scope)
        {
            var saved = Loc.GetCurrentSettings();
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            try
            {
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "mp-settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English }, persist: false);

                var pubIssue = new Issue(
                    "Published Coordination Item",
                    isPublished: true,
                    createdBy: "Coordinator X",
                    elementRefs: new[] { new IssueElementRef { RevitElementId = 5511 } });
                var draftIssue = new Issue("Local Draft Item", isPublished: false);
                scope.Database.Add(pubIssue);
                scope.Database.Add(draftIssue);

                var buildingSrc = new MeetingBuildingSource
                {
                    BuildingCode = "B1",
                    IsActiveDocument = true,
                    DatabasePath = scope.Database.DatabasePath,
                    Included = true
                };

                var dsDefault = MeetingPackDataBuilder.BuildDataset(
                    new MeetingPackProfile { ProjectName = "Demo Tower", IncludeDrafts = false, Buildings = { buildingSrc } },
                    scope.Database,
                    null);
                Equal(1, dsDefault.TotalIssues);
                Equal("Published Coordination Item", dsDefault.Buildings[0].Issues[0].Title);

                var dsWithDrafts = MeetingPackDataBuilder.BuildDataset(
                    new MeetingPackProfile { ProjectName = "Demo Tower", IncludeDrafts = true, Buildings = { buildingSrc } },
                    scope.Database,
                    null);
                Equal(2, dsWithDrafts.TotalIssues);

                var workbookPath = Path.Combine(scope.Root, "MeetingPack.xlsx");
                var excel = new MeetingPackExcelService();
                excel.ExportWorkbook(dsDefault, workbookPath);
                excel.ExportWorkbook(dsDefault, workbookPath); // overwrite atomically

                Equal(0, Directory.GetFiles(scope.Root, "MeetingPack.xlsx.*.tmp").Length);
                using (var archive = ZipFile.OpenRead(workbookPath))
                {
                    using (var s1 = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml").Open()))
                    {
                        True(s1.ReadToEnd().Contains("BIM Coordination Meeting Agenda"), "Sheet 1 uses English banner");
                    }
                    using (var s3 = new StreamReader(archive.GetEntry("xl/worksheets/sheet3.xml").Open()))
                    {
                        var issueLogXml = s3.ReadToEnd();
                        True(issueLogXml.Contains("Revit Element IDs"), "Issue Log includes Revit Element IDs header");
                        True(issueLogXml.Contains("Created / Closed By"), "Issue Log includes Actor column");
                        True(issueLogXml.Contains("5511"), "Issue Log exports element ID");
                    }
                }
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestManualSyncBundlesTeamDirectoryAndCoordinateMode(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var saved = Loc.GetCurrentSettings();
            try
            {
                var peerADir = Path.Combine(scope.Root, "peerA");
                var peerBDir = Path.Combine(scope.Root, "peerB");
                Directory.CreateDirectory(peerADir);
                Directory.CreateDirectory(peerBDir);

                // Peer A prepares TeamDirectory + issue
                AppSettingsService.CustomSettingsFilePath = Path.Combine(peerADir, "settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English, UserDisplayName = "Peer A" }, true);
                TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                    new TeamDirectoryDocument
                    {
                        Members =
                        {
                            new TeamMemberEntry
                            {
                                DisplayName = "Arisa T.",
                                Email = "arisa@bimm.co.th",
                                Role = "Lead Architect",
                                DisciplineCode = "AR",
                                WindowsUser = "DOM\\arisa"
                            }
                        }
                    },
                    updatedByOverride: "Peer A");

                var issue = new Issue("Manual Sync Issue", isPublished: true, coordinateMode: CoordinateSystemMode.ProjectInternal);
                scope.Database.Add(issue);
                var syncA = new IssueSyncService(scope.Database, new IssueImageService(scope.Database), new IssueAttachmentService(scope.Database));
                var pkgPath = Path.Combine(scope.Root, "manual-pack.bimsync");
                syncA.ExportPackage(
                    pkgPath,
                    SyncExportScope.AllPublished,
                    new[] { issue },
                    null,
                    false,
                    false,
                    false,
                    "ModelA",
                    scope.ModelKey,
                    coordinateMode: CoordinateSystemMode.ProjectInternal);

                using (var archive = ZipFile.OpenRead(pkgPath))
                {
                    True(archive.GetEntry(TeamDirectoryService.DirectoryFileName) != null, "Manual .bimsync bundles team_directory.json");
                    using (var r = new StreamReader(archive.GetEntry("sync-manifest.xml").Open()))
                    {
                        True(r.ReadToEnd().Contains("<CoordinateMode>ProjectInternal</CoordinateMode>"), "Manual manifest records passed CoordinateMode");
                    }
                }

                // Peer B imports manual .bimsync on empty local TeamDirectory cache
                AppSettingsService.CustomSettingsFilePath = Path.Combine(peerBDir, "settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English, UserDisplayName = "Peer B" }, true);
                using var dbB = new IssueDatabase(scope.ModelKey + ".peerb", DatabaseStorageMode.SharedSiblingFolder, null, false);
                var syncB = new IssueSyncService(dbB, new IssueImageService(dbB), new IssueAttachmentService(dbB));
                var analysis = syncB.AnalyzePackage(pkgPath, scope.ModelKey + ".peerb", "ModelA");
                analysis.CrossModelApproved = true;
                syncB.ApplyMerge(analysis);
                IssueSyncService.CleanupAnalysis(analysis);

                var mergedDir = TeamDirectoryService.Load();
                True(mergedDir.Members.Any(m => m.DisplayName == "Arisa T."), "Manual .bimsync import merges bundled team_directory.json");
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestExcelReimportViewpointAndThaiFields(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var saved = Loc.GetCurrentSettings();
            try
            {
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "excel-import-settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.Thai, UserDisplayName = "Nadia K." }, persist: false);

                var vpGuid = Guid.NewGuid().ToString("D");
                var existing = new Issue(
                    "Linked Viewpoint Issue",
                    "Has Navisworks viewpoint",
                    IssueStatus.InProgress,
                    IssuePriority.High,
                    "Alice",
                    IssueSourceType.Manual,
                    null,
                    vpGuid,
                    elementRefs: new[] { new IssueElementRef { RevitElementId = 778899 } },
                    createdBy: "Original Creator");
                scope.Database.Add(existing);

                var excel = new IssueExcelService();
                var scopedBook = Path.Combine(scope.Root, "scoped-vp.xlsx");
                excel.Export(
                    new[] { existing },
                    new Dictionary<Guid, byte[]>(),
                    scopedBook,
                    ExcelImageExportMode.FloatingInCell,
                    null,
                    scope.Database.Owner.ModelId,
                    scope.Database.Owner.DatabaseId,
                    new Dictionary<Guid, string> { [existing.Id] = "Latest note" });

                // Re-import against existing issues marks scoped row as Duplicate - skipped
                var previewWithDb = excel.ReadImportPreview(
                    scopedBook,
                    scope.Database.GetAll(),
                    null,
                    null,
                    scope.Database.Owner.ModelId,
                    scope.Database.Owner.DatabaseId);
                Equal(1, previewWithDb.Count);
                Equal("Duplicate - skipped", previewWithDb[0].Result);
                True(!previewWithDb[0].IsImportable, "Scoped existing row flagged Duplicate - skipped in preview");

                // Re-import without existingIssues preview list must still skip cleanly in AddImportedIssues despite ViewpointReference!
                var previewFresh = excel.ReadImportPreview(
                    scopedBook,
                    Array.Empty<Issue>(),
                    null,
                    null,
                    scope.Database.Owner.ModelId,
                    scope.Database.Owner.DatabaseId);
                Equal(1, previewFresh.Count);
                True(previewFresh[0].IsImportable, "Scoped row importable when parsed without knownIds");
                Equal("Original Creator", previewFresh[0].Issue.CreatedBy);
                True(previewFresh[0].Issue.ElementRefs.Any(r => r.RevitElementId == 778899), "Revit Element ID restored into ElementRefs");

                var added = scope.Database.AddImportedIssues(new[] { previewFresh[0].Issue }, out var skipped);
                Equal(0, added);
                Equal(1, skipped);

                // Thai-localized manual workbook (Priority/Visibility/RootCause/SourceType in Thai)
                var thBook = Path.Combine(scope.Root, "thai-manual.xlsx");
                using (var fs = new FileStream(thBook, FileMode.Create, FileAccess.ReadWrite))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    WriteZipText(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
                    WriteZipText(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    WriteZipText(zip, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Issues\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                    WriteZipText(zip, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                    WriteZipText(zip, "xl/worksheets/sheet1.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                        + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                        + "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Title</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>Description</t></is></c><c r=\"C1\" t=\"inlineStr\"><is><t>Status</t></is></c><c r=\"D1\" t=\"inlineStr\"><is><t>Priority</t></is></c><c r=\"E1\" t=\"inlineStr\"><is><t>Assignee</t></is></c><c r=\"F1\" t=\"inlineStr\"><is><t>SourceType</t></is></c><c r=\"G1\" t=\"inlineStr\"><is><t>SourceReference</t></is></c><c r=\"H1\" t=\"inlineStr\"><is><t>RootCause</t></is></c><c r=\"I1\" t=\"inlineStr\"><is><t>Visibility</t></is></c><c r=\"J1\" t=\"inlineStr\"><is><t>Revit Element IDs</t></is></c><c r=\"K1\" t=\"inlineStr\"><is><t>Created by</t></is></c></row>"
                        + "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>Thai Excel Row</t></is></c><c r=\"B2\" t=\"inlineStr\"><is><t>Desc</t></is></c><c r=\"C2\" t=\"inlineStr\"><is><t>รอตรวจสอบ</t></is></c><c r=\"D2\" t=\"inlineStr\"><is><t>วิกฤต</t></is></c><c r=\"E2\" t=\"inlineStr\"><is><t>Somchai</t></is></c><c r=\"F2\" t=\"inlineStr\"><is><t>สร้างเอง</t></is></c><c r=\"G2\" t=\"inlineStr\"><is><t></t></is></c><c r=\"H2\" t=\"inlineStr\"><is><t>ข้อขัดแย้งด้านการออกแบบ</t></is></c><c r=\"I2\" t=\"inlineStr\"><is><t>ฉบับร่าง</t></is></c><c r=\"J2\" t=\"inlineStr\"><is><t>#3210; abc-uid</t></is></c><c r=\"K2\" t=\"inlineStr\"><is><t>Author TH</t></is></c></row>"
                        + "</sheetData></worksheet>");
                }

                var thRow = excel.ReadImportPreview(thBook, Array.Empty<Issue>()).Single();
                True(thRow.IsImportable, "Thai-localized workbook imports cleanly: " + thRow.Details);
                Equal(IssueStatus.InReview, thRow.Issue.Status);
                Equal(IssuePriority.Critical, thRow.Issue.Priority);
                Equal(IssueSourceType.Manual, thRow.Issue.SourceType);
                Equal("Design Conflict", thRow.Issue.RootCause);
                True(!thRow.Issue.IsPublished, "Thai Draft visibility sets IsPublished=false");
                Equal("Author TH", thRow.Issue.CreatedBy);
                Equal(2, thRow.Issue.ElementRefs.Count);
                Equal(3210L, thRow.Issue.ElementRefs[0].RevitElementId);
                Equal("abc-uid", thRow.Issue.ElementRefs[1].RevitUniqueId);
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void WriteZipText(ZipArchive zip, string entryName, string content)
        {
            using var s = zip.CreateEntry(entryName).Open();
            using var w = new StreamWriter(s, new System.Text.UTF8Encoding(false));
            w.Write(content);
        }

        private static void TestBcfSelectionImportWithoutFalseWarning(Scope scope)
        {
            var issue = new Issue(
                "BCF Selection RoundTrip",
                "With elements",
                IssueStatus.Open,
                IssuePriority.High,
                cameraPose: new IssueCameraPose
                {
                    PosX = 1, PosY = 2, PosZ = 3,
                    DirX = 0, DirY = 1, DirZ = 0,
                    UpX = 0, UpY = 0, UpZ = 1,
                    IsPerspective = true,
                    FieldOfViewDegrees = 50
                },
                elementRefs: new[]
                {
                    new IssueElementRef { RevitElementId = 987654 },
                    new IssueElementRef { RevitUniqueId = "elem-guid-xyz" }
                });
            var images = new IssueImageService(scope.Database);
            var bcf = new BcfService();
            var bcfZipPath = Path.Combine(scope.Root, "roundtrip.bcfzip");
            bcf.Export(new[] { issue }, bcfZipPath, null, images, out _, out var vpCount, out _, out _, null);
            Equal(1, vpCount);

            var preview = bcf.ReadImportPreview(bcfZipPath, Array.Empty<Issue>()).Single();
            True(preview.IsImportable, "BCFZIP imports cleanly");
            True(!preview.Details.Contains("BCF selection"), "No false Selection warning emitted: " + preview.Details);
            Equal(2, preview.ElementCount);
            Equal(2, preview.Issue.ElementRefs.Count);
            True(preview.Issue.ElementRefs.Any(r => r.RevitElementId == 987654 || r.RevitUniqueId == "987654"), "Numeric element restored");
            True(preview.Issue.ElementRefs.Any(r => r.RevitUniqueId == "elem-guid-xyz"), "UniqueId element restored");
        }

        private static void TestManualSyncZeroIssueSelectionStillMergesTeamDirectory(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var saved = Loc.GetCurrentSettings();
            try
            {
                var peerADir = Path.Combine(scope.Root, "peerA0");
                var peerBDir = Path.Combine(scope.Root, "peerB0");
                Directory.CreateDirectory(peerADir);
                Directory.CreateDirectory(peerBDir);

                AppSettingsService.CustomSettingsFilePath = Path.Combine(peerADir, "settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English, UserDisplayName = "Peer A0" }, true);
                TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                    new TeamDirectoryDocument
                    {
                        Members =
                        {
                            new TeamMemberEntry
                            {
                                DisplayName = "Directory Update Member",
                                Email = "dir@bimm.co.th",
                                Role = "BIM Manager",
                                DisciplineCode = "BIM",
                                WindowsUser = "DOM\\dirmember"
                            }
                        }
                    },
                    updatedByOverride: "Peer A0");

                var issue = new Issue("Existing Shared Issue", isPublished: true);
                scope.Database.Add(issue);
                var pkgPath = Path.Combine(scope.Root, "dir-only.bimsync");
                var syncA = new IssueSyncService(scope.Database, new IssueImageService(scope.Database), new IssueAttachmentService(scope.Database));
                syncA.ExportPackage(pkgPath, SyncExportScope.AllPublished, new[] { issue }, null, false, false, false, "M", scope.ModelKey);

                AppSettingsService.CustomSettingsFilePath = Path.Combine(peerBDir, "settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English, UserDisplayName = "Peer B0" }, true);
                using var dbB = new IssueDatabase(scope.ModelKey + ".b0", DatabaseStorageMode.SharedSiblingFolder, null, false);
                var syncB = new IssueSyncService(dbB, new IssueImageService(dbB), new IssueAttachmentService(dbB));
                var analysis = syncB.AnalyzePackage(pkgPath, scope.ModelKey + ".b0", "M");
                analysis.CrossModelApproved = true;
                foreach (var item in analysis.Items)
                {
                    item.Included = false;
                    item.Decision = SyncResolutionDecision.Skip;
                }
                syncB.ApplyMerge(analysis);
                IssueSyncService.CleanupAnalysis(analysis);

                var merged = TeamDirectoryService.Load();
                True(merged.Members.Any(m => m.DisplayName == "Directory Update Member"), "TeamDirectory merged even when selected.Count == 0");
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestCustomFieldAndTemplateXmlImportRoundTrip(Scope scope)
        {
            var prevTemplatesPath = BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.CustomTemplatesFilePath;
            try
            {
                var cfId = Guid.NewGuid();
                var cfPath = Path.Combine(scope.Root, "custom-fields.xml");
                BIMIssueManager.AddIn.Infrastructure.CustomFields.CustomFieldXmlService.ExportToFile(
                    new[]
                    {
                        new CustomFieldDefinition
                        {
                            Id = cfId,
                            Name = "SystemZone",
                            FieldType = CustomFieldType.Text,
                            IsRequired = true,
                            IsActive = true
                        }
                    },
                    cfPath);
                BIMIssueManager.AddIn.Infrastructure.CustomFields.CustomFieldXmlService.ExportToFile(
                    new[]
                    {
                        new CustomFieldDefinition
                        {
                            Id = cfId,
                            Name = "SystemZone",
                            FieldType = CustomFieldType.Text,
                            IsRequired = true,
                            IsActive = true
                        }
                    },
                    cfPath);
                Equal(0, Directory.GetFiles(scope.Root, "custom-fields.xml.*.tmp").Length);
                var loadedCfs = BIMIssueManager.AddIn.Infrastructure.CustomFields.CustomFieldXmlService.ImportFromFile(cfPath);
                Equal(1, loadedCfs.Count);
                Equal(cfId, loadedCfs[0].Id);

                var tplPath = Path.Combine(scope.Root, "thai-tpl.xml");
                File.WriteAllText(
                    tplPath,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                    + "<IssueTemplates><Template Id=\"" + Guid.NewGuid().ToString("D") + "\">"
                    + "<Name>Thai Template</Name>"
                    + "<IssueType>การชนกัน (Clash)</IssueType>"
                    + "<IssueSubtype>ชนกันโดยตรง (Hard Clash)</IssueSubtype>"
                    + "<DefaultStatus>รอตรวจสอบ</DefaultStatus>"
                    + "<DefaultPriority>วิกฤต</DefaultPriority>"
                    + "<DefaultRootCause>ระยะเคลียร์ / พื้นที่ไม่พอ</DefaultRootCause>"
                    + "</Template></IssueTemplates>");
                var importedTpls = BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.ImportFromFile(tplPath);
                Equal(1, importedTpls.Count);
                Equal(IssueStatus.InReview, importedTpls[0].DefaultStatus);
                Equal(IssuePriority.Critical, importedTpls[0].DefaultPriority);
                Equal("Clash", importedTpls[0].IssueType);
                Equal("Hard Clash", importedTpls[0].IssueSubtype);
                Equal("Clearance / Space", importedTpls[0].DefaultRootCause);
            }
            finally
            {
                BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.CustomTemplatesFilePath = prevTemplatesPath;
            }
        }

        private static void TestAppSettingsNwfAutoSaveRoundTrip(Scope scope)
        {
            var defaults = new AppSettings();
            True(defaults.ShowUnsavedNwfReminder, "Default ShowUnsavedNwfReminder=true");
            True(!defaults.AutoSaveNwfEnabled, "Default AutoSaveNwfEnabled=false");
            Equal(NwfAutoSaveMode.Debounce30Seconds, defaults.AutoSaveNwfMode);
            Equal(30, defaults.GetAutoSaveNwfDelaySeconds());
            True(defaults.AutoSaveEditorDraft, "Default AutoSaveEditorDraft=true");

            var prevPath = AppSettingsService.CustomSettingsFilePath;
            try
            {
                var settingsPath = Path.Combine(scope.Root, "settings-nwf.xml");
                AppSettingsService.CustomSettingsFilePath = settingsPath;

                // Legacy XML missing new elements must keep safe defaults.
                File.WriteAllText(settingsPath, "<?xml version=\"1.0\" encoding=\"utf-8\"?><Settings><Language>English</Language></Settings>");
                var legacyLoaded = AppSettingsService.Load();
                True(legacyLoaded.ShowUnsavedNwfReminder, "Legacy XML defaults ShowUnsavedNwfReminder=true");
                True(!legacyLoaded.AutoSaveNwfEnabled, "Legacy XML defaults AutoSaveNwfEnabled=false");
                Equal(NwfAutoSaveMode.Debounce30Seconds, legacyLoaded.AutoSaveNwfMode);
                True(legacyLoaded.AutoSaveEditorDraft, "Legacy XML defaults AutoSaveEditorDraft=true");

                var updated = legacyLoaded.Clone();
                updated.ShowUnsavedNwfReminder = false;
                updated.AutoSaveNwfEnabled = true;
                updated.AutoSaveNwfMode = NwfAutoSaveMode.BatchOnly;
                updated.AutoSaveEditorDraft = false;
                Equal(0, updated.GetAutoSaveNwfDelaySeconds());
                AppSettingsService.Save(updated, legacyLoaded);

                var reloaded = AppSettingsService.Load();
                True(!reloaded.ShowUnsavedNwfReminder, "Reloaded ShowUnsavedNwfReminder=false");
                True(reloaded.AutoSaveNwfEnabled, "Reloaded AutoSaveNwfEnabled=true");
                Equal(NwfAutoSaveMode.BatchOnly, reloaded.AutoSaveNwfMode);
                True(!reloaded.AutoSaveEditorDraft, "Reloaded AutoSaveEditorDraft=false");

                var cloned = reloaded.Clone();
                True(!cloned.ShowUnsavedNwfReminder && cloned.AutoSaveNwfEnabled && cloned.AutoSaveNwfMode == NwfAutoSaveMode.BatchOnly && !cloned.AutoSaveEditorDraft,
                    "Clone preserves all NWF/draft properties");
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevPath;
            }
        }

        private static void TestNwfAutoSaveCoordinatorStateAndGuards()
        {
            Equal(BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfDocumentSaveEligibility.UntitledOrUnavailable,
                BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfAutoSaveCoordinator.EvaluateDocumentEligibility(null));
            Equal(BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfDocumentSaveEligibility.ReadOnlyOrNwd,
                BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfAutoSaveCoordinator.EvaluateDocumentEligibility(@"C:\Model\Proj.nwd"));
            Equal(BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfDocumentSaveEligibility.EligibleNwf,
                BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfAutoSaveCoordinator.EvaluateDocumentEligibility(@"C:\Model\Proj.nwf"));

            var roTemp = Path.Combine(Path.GetTempPath(), "bim_ro_test_" + Guid.NewGuid().ToString("N") + ".nwf");
            File.WriteAllText(roTemp, "stub");
            try
            {
                File.SetAttributes(roTemp, File.GetAttributes(roTemp) | FileAttributes.ReadOnly);
                Equal(BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfDocumentSaveEligibility.ReadOnlyOrNwd,
                    BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfAutoSaveCoordinator.EvaluateDocumentEligibility(roTemp));
            }
            finally
            {
                try
                {
                    if (File.Exists(roTemp))
                    {
                        File.SetAttributes(roTemp, FileAttributes.Normal);
                        File.Delete(roTemp);
                    }
                }
                catch { }
            }

            var settings = new AppSettings
            {
                ShowUnsavedNwfReminder = true,
                AutoSaveNwfEnabled = true,
                AutoSaveNwfMode = NwfAutoSaveMode.Debounce15Seconds
            };
            var docPath = @"C:\Model\Coord.nwf";
            var canSaveNow = true;
            var throwOnSave = false;
            var saveCalls = 0;

            using var coord = new BIMIssueManager.AddIn.Infrastructure.Viewpoints.NwfAutoSaveCoordinator(
                () => settings,
                () => docPath,
                () => canSaveNow,
                () =>
                {
                    if (throwOnSave)
                    {
                        throw new IOException("Simulated OneDrive file lock");
                    }
                    saveCalls++;
                    return true;
                },
                enableUiTimer: false);

            var id1 = Guid.NewGuid();
            var id2 = Guid.NewGuid();
            coord.MarkIssuePending(id1);
            True(coord.HasPendingChanges && coord.PendingCount == 1 && coord.IsIssuePending(id1), "Marked issue 1 pending");
            True(coord.IsCountingDown && coord.CountdownSecondsRemaining == 15, "Started 15s countdown");

            coord.SimulateTickForTest();
            Equal(14, coord.CountdownSecondsRemaining);

            coord.PauseAutoSave();
            True(coord.IsPaused && !coord.IsCountingDown, "Pause stops countdown");
            coord.ResumeAutoSave();
            True(!coord.IsPaused && coord.IsCountingDown && coord.CountdownSecondsRemaining == 15, "Resume restarts debounce");

            // Modal dialog open blocks auto-save at 1s without saving
            canSaveNow = false;
            for (var i = 0; i < 20; i++)
            {
                coord.SimulateTickForTest();
            }
            Equal(0, saveCalls);
            Equal(1, coord.CountdownSecondsRemaining);

            // Simulate OneDrive lock error
            canSaveNow = true;
            throwOnSave = true;
            coord.SimulateTickForTest();
            Equal(0, saveCalls);
            True(!string.IsNullOrEmpty(coord.LastSaveError) && coord.IsIssuePending(id1), "Save failure preserves pending state");

            // External Ctrl+S clears error and pending IDs
            throwOnSave = false;
            coord.MarkDocumentSavedExternally();
            True(!coord.HasPendingChanges && string.IsNullOrEmpty(coord.LastSaveError), "External save clears pending and error");

            // Switching to .nwd blocks TrySaveNow
            docPath = @"C:\Model\Published.nwd";
            coord.MarkIssuePending(id1);
            True(!coord.IsCountingDown, ".nwd must never start auto-save countdown");
            True(!coord.TrySaveNow(out _), ".nwd must block TrySaveNow");
            Equal(0, saveCalls);

            // Batch coalescing in BatchOnly mode fires once at EndBatch
            docPath = @"C:\Model\Coord.nwf";
            settings.AutoSaveNwfMode = NwfAutoSaveMode.BatchOnly;
            coord.Reset();
            coord.BeginBatch();
            coord.MarkIssuesPending(new[] { id1, id2 });
            Equal(0, saveCalls);
            coord.EndBatch();
            Equal(1, saveCalls);
            True(!coord.HasPendingChanges, "BatchOnly auto-save cleared pending batch items");
        }

        private static void TestIssueDraftStoreAndEditorRecovery(Scope scope)
        {
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                var prevDraftDir = IssueDraftStore.CustomDraftRootDirectory;
                var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
                var saved = Loc.GetCurrentSettings().Clone();
                try
                {
                    var settingsPath = Path.Combine(scope.Root, "draft-settings.xml");
                    AppSettingsService.CustomSettingsFilePath = settingsPath;
                    IssueDraftStore.CustomDraftRootDirectory = Path.Combine(scope.Root, "Drafts");

                    var s = saved.Clone();
                    s.AutoSaveEditorDraft = true;
                    Loc.ApplySettings(s, persist: false);

                    var modelKey = Path.Combine(scope.Root, "Proj.nwf");
                    var issue = new Issue(
                        "Original Title",
                        "Original Desc",
                        IssueStatus.Open,
                        IssuePriority.Normal,
                        assignee: "Alice");

                    // 1. Pre-existing draft on disk triggers banner & restores fields while respecting locked status
                    IssueDraftStore.Save(modelKey, issue.Id, new IssueEditorDraft
                    {
                        SavedAtUtc = DateTime.UtcNow,
                        IsNewIssue = false,
                        IssueId = issue.Id,
                        Title = "Recovered Draft Title",
                        Description = "Typed before crash",
                        Status = IssueStatus.InProgress,
                        Priority = IssuePriority.Critical,
                        SaveAsDraft = true
                    });

                    // First open -> Cancel WITHOUT restoring must keep prior crash draft intact!
                    using (var untouchedForm = new IssueEditorForm(issue, false, modelKey))
                    {
                        untouchedForm.Show();
                        System.Windows.Forms.Application.DoEvents();
                        True(untouchedForm.IsDraftBannerVisibleForTest, "Recovery banner shown when prior draft exists");
                        untouchedForm.DialogResult = System.Windows.Forms.DialogResult.Cancel;
                        untouchedForm.Close();
                    }
                    True(IssueDraftStore.TryLoad(modelKey, issue.Id) != null, "Untouched prior draft survives plain Cancel");

                    // Second open -> Restore draft (with locked status), edit, flush, then Cancel deletes session draft
                    using (var restoreForm = new IssueEditorForm(issue, false, modelKey))
                    {
                        restoreForm.SetCanChangeStatus(false);
                        restoreForm.Show();
                        System.Windows.Forms.Application.DoEvents();
                        True(restoreForm.IsDraftBannerVisibleForTest, "Recovery banner visible before restore");
                        restoreForm.TriggerRestoreDraftForTest();
                        True(!restoreForm.IsDraftBannerVisibleForTest, "Recovery banner hides after restore");
                        Equal("Recovered Draft Title", restoreForm.TitleTextBoxForTest.Text);
                        Equal("Typed before crash", restoreForm.DescriptionTextBoxForTest.Text);
                        Equal(IssueStatus.Open, (IssueStatus)restoreForm.StatusComboBoxForTest.SelectedItem);

                        restoreForm.TitleTextBoxForTest.Text = "Edited Session Title";
                        restoreForm.FlushDraftSaveForTest();
                        var flushed = IssueDraftStore.TryLoad(modelKey, issue.Id);
                        True(flushed != null && flushed.Title == "Edited Session Title", "Flush writes current draft snapshot");

                        restoreForm.DialogResult = System.Windows.Forms.DialogResult.Cancel;
                        restoreForm.Close();
                    }
                    True(IssueDraftStore.TryLoad(modelKey, issue.Id) == null, "Cancel rollback deletes session-written draft");
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    IssueDraftStore.CustomDraftRootDirectory = prevDraftDir;
                    AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                    Loc.ApplySettings(saved, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (threadError != null) throw new Exception("Draft recovery STA test failed", threadError);
        }

        private static void TestIssueCardListBoxNwfPendingRendering()
        {
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                var saved = Loc.GetCurrentSettings().Clone();
                try
                {
                    var issue = new Issue(
                        "Pending .nwf Card",
                        "Test card rendering",
                        IssueStatus.InProgress,
                        IssuePriority.High,
                        assignee: "Somchai",
                        viewpointReference: Guid.NewGuid().ToString("D"));

                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var ls = saved.Clone();
                        ls.Language = lang;
                        Loc.ApplySettings(ls, persist: false);

                        foreach (var key in new[]
                        {
                            "Card.NwfPending", "Card.NwfPendingShort", "NwfSave.BannerManual",
                            "NwfSave.BannerAutoCountdown", "Settings.NwfSaveSection", "Editor.DraftFoundBanner"
                        })
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && val != key, $"Loc key '{key}' exists for {lang}");
                        }

                        foreach (var width in new[] { 420, 270 })
                        {
                            using var list = new IssueCardListBox(_ => null, _ => 2, _ => false);
                            list.SetPendingNwfSaveProvider(id => id == issue.Id);
                            list.Size = new System.Drawing.Size(width, 150);
                            list.DataSource = new[] { issue };
                            list.CreateControl();
                            using var bmp = new System.Drawing.Bitmap(width, 150);
                            list.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, width, 150));
                        }
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    Loc.ApplySettings(saved, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (threadError != null) throw new Exception("Card rendering STA test failed", threadError);
        }

        private static void TestClashAutoVerifyCandidateFiltering()
        {
            var baseTime = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
            Issue MakeIssue(string title, IssueStatus status, string assignee)
            {
                return new Issue(
                    Guid.NewGuid(), title, "", status, IssuePriority.Normal, assignee,
                    baseTime, baseTime, IssueSourceType.Clash, "Test/Clash", null,
                    null, null, null, 1, null, null, null, null, null, null, null, true, null, null);
            }

            var resolvedTwoImgs = MakeIssue("Resolved 2 imgs", IssueStatus.Open, "Somchai");
            var approvedNewImg = MakeIssue("Approved newer img", IssueStatus.InProgress, "Somchai");
            var resolvedOneOldImg = MakeIssue("Resolved 1 initial img", IssueStatus.Open, "Somchai");
            var resolvedLockedUser = MakeIssue("Resolved locked user", IssueStatus.Open, "Narin");
            var activeIssue = MakeIssue("Still active clash", IssueStatus.Open, "Somchai");
            var alreadyClosed = MakeIssue("Already closed", IssueStatus.Closed, "Somchai");

            var imgs = new Dictionary<Guid, IList<IssueImage>>
            {
                [resolvedTwoImgs.Id] = new List<IssueImage>
                {
                    new IssueImage(Guid.NewGuid(), resolvedTwoImgs.Id, "img1.png", baseTime, 1),
                    new IssueImage(Guid.NewGuid(), resolvedTwoImgs.Id, "img2.png", baseTime.AddMinutes(5), 2)
                },
                [approvedNewImg.Id] = new List<IssueImage>
                {
                    new IssueImage(Guid.NewGuid(), approvedNewImg.Id, "img1.png", baseTime.AddMinutes(10), 1)
                },
                [resolvedOneOldImg.Id] = new List<IssueImage>
                {
                    new IssueImage(Guid.NewGuid(), resolvedOneOldImg.Id, "img1.png", baseTime.AddSeconds(5), 1)
                },
                [resolvedLockedUser.Id] = new List<IssueImage>
                {
                    new IssueImage(Guid.NewGuid(), resolvedLockedUser.Id, "img1.png", baseTime, 1),
                    new IssueImage(Guid.NewGuid(), resolvedLockedUser.Id, "img2.png", baseTime.AddMinutes(3), 2)
                }
            };

            var rows = new[]
            {
                new ClashSyncRow(resolvedTwoImgs, null, Autodesk.Navisworks.Api.Clash.ClashResultStatus.Resolved, "Somchai", false, true, true),
                new ClashSyncRow(approvedNewImg, null, Autodesk.Navisworks.Api.Clash.ClashResultStatus.Approved, "Somchai", false, true, true),
                new ClashSyncRow(resolvedOneOldImg, null, Autodesk.Navisworks.Api.Clash.ClashResultStatus.Resolved, "Somchai", false, true, true),
                new ClashSyncRow(resolvedLockedUser, null, Autodesk.Navisworks.Api.Clash.ClashResultStatus.Resolved, "Narin", false, true, true),
                new ClashSyncRow(activeIssue, null, Autodesk.Navisworks.Api.Clash.ClashResultStatus.Active, "Somchai", true, true, false),
                new ClashSyncRow(alreadyClosed, null, Autodesk.Navisworks.Api.Clash.ClashResultStatus.Resolved, "Somchai", true, true, false),
                new ClashSyncRow(MakeIssue("Missing clash", IssueStatus.Open, "Somchai"), null, null, "", false, true, false)
            };

            var candidates = BIMIssueManager.AddIn.Infrastructure.Clash.ClashAutoVerifyService.BuildCandidatesFromSyncRows(
                rows,
                id => imgs.TryGetValue(id, out var list) ? list : Array.Empty<IssueImage>(),
                issue => string.Equals(issue.Assignee, "Somchai", StringComparison.OrdinalIgnoreCase),
                requirePhotoDefaultSelection: true);

            Equal(4, candidates.Count);
            var c1 = candidates.Single(c => c.Issue.Id == resolvedTwoImgs.Id);
            var c2 = candidates.Single(c => c.Issue.Id == approvedNewImg.Id);
            var c3 = candidates.Single(c => c.Issue.Id == resolvedOneOldImg.Id);
            var c4 = candidates.Single(c => c.Issue.Id == resolvedLockedUser.Id);

            True(c1.HasVerificationPhoto && c1.CanCurrentUserClose && c1.IsSelected, "2 images => verified and preselected");
            True(c2.HasVerificationPhoto && c2.CanCurrentUserClose && c2.IsSelected, "Newer image => verified and preselected");
            True(!c3.HasVerificationPhoto && c3.CanCurrentUserClose && !c3.IsSelected, "Initial-only photo => unselected when requirePhotoDefaultSelection=true");
            True(c4.HasVerificationPhoto && !c4.CanCurrentUserClose && !c4.IsSelected, "Unauthorized user => locked and unselected");

            var allAllowedCandidates = BIMIssueManager.AddIn.Infrastructure.Clash.ClashAutoVerifyService.BuildCandidatesFromSyncRows(
                rows,
                id => imgs.TryGetValue(id, out var list) ? list : Array.Empty<IssueImage>(),
                issue => string.Equals(issue.Assignee, "Somchai", StringComparison.OrdinalIgnoreCase),
                requirePhotoDefaultSelection: false);
            True(allAllowedCandidates.Single(c => c.Issue.Id == resolvedOneOldImg.Id).IsSelected, "Selected when requirePhotoDefaultSelection=false");
            True(!allAllowedCandidates.Single(c => c.Issue.Id == resolvedLockedUser.Id).IsSelected, "Locked stays unselected even when requirePhotoDefaultSelection=false");
        }

        private static void TestBeforeAfterImageCompareFormLifecycle(Scope scope)
        {
            var issue = new Issue("Duct vs Beam Clash", "", IssueStatus.InProgress, IssuePriority.High);
            scope.Database.Add(issue);
            var imgSvc = new IssueImageService(scope.Database);
            using (var b1 = new System.Drawing.Bitmap(24, 24))
            using (var b2 = new System.Drawing.Bitmap(24, 24))
            {
                using (var g = System.Drawing.Graphics.FromImage(b1)) g.Clear(System.Drawing.Color.Firebrick);
                using (var g = System.Drawing.Graphics.FromImage(b2)) g.Clear(System.Drawing.Color.SeaGreen);
                imgSvc.AddSnapshot(issue.Id, b1);
                imgSvc.AddSnapshot(issue.Id, b2);
            }

            var images = imgSvc.GetIssueImages(issue.Id);
            Equal(2, images.Count);

            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    using (var locked = new BeforeAfterImageCompareForm(issue, images, imgSvc, canApproveAndClose: false))
                    {
                        locked.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                        locked.Location = new System.Drawing.Point(-2000, -2000);
                        locked.Show();
                        True(!locked.ApproveButtonForTest.Visible && !locked.ApproveButtonForTest.Enabled, "Approve button hidden & disabled when locked");
                        True(!locked.IsWipeModeForTest, "Starts in Side-by-Side mode");
                        locked.ToggleWipeModeForTest(true);
                        True(locked.IsWipeModeForTest, "Switched to Wipe Slider mode");
                        locked.SetWipePercentForTest(35);
                        using var bmp = new System.Drawing.Bitmap(400, 260);
                        locked.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 400, 260));
                    }

                    using (var allowed = new BeforeAfterImageCompareForm(issue, images, imgSvc, canApproveAndClose: true))
                    {
                        allowed.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                        allowed.Location = new System.Drawing.Point(-2000, -2000);
                        allowed.Show();
                        True(allowed.ApproveButtonForTest.Visible && allowed.ApproveButtonForTest.Enabled, "Approve button visible & enabled when allowed");
                        allowed.ApproveButtonForTest.PerformClick();
                        True(allowed.ApproveAndCloseRequested, "ApproveAndCloseRequested set on click");
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (threadError != null) throw new Exception("BeforeAfterImageCompareForm STA test failed", threadError);
        }

        private static void TestVisualReportBeforeAfterHtml(Scope scope)
        {
            var twoImgIssue = new Issue("Two image issue", "Fixed view", IssueStatus.Closed, IssuePriority.Normal);
            var oneImgIssue = new Issue("One image issue", "Single view", IssueStatus.Open, IssuePriority.High);
            scope.Database.Add(twoImgIssue);
            scope.Database.Add(oneImgIssue);

            var imgSvc = new IssueImageService(scope.Database);
            using (var b1 = new System.Drawing.Bitmap(20, 20))
            using (var b2 = new System.Drawing.Bitmap(20, 20))
            {
                using (var g = System.Drawing.Graphics.FromImage(b1)) g.Clear(System.Drawing.Color.Crimson);
                using (var g = System.Drawing.Graphics.FromImage(b2)) g.Clear(System.Drawing.Color.ForestGreen);
                imgSvc.AddSnapshot(twoImgIssue.Id, b1);
                imgSvc.AddSnapshot(twoImgIssue.Id, b2);
                imgSvc.AddSnapshot(oneImgIssue.Id, b1);
            }

            var dataSet = BIMIssueManager.AddIn.Infrastructure.Reporting.IssueReportDataBuilder.Build(
                scope.Database,
                imgSvc,
                null,
                Array.Empty<CustomFieldDefinition>(),
                new[] { twoImgIssue, oneImgIssue },
                includeDrafts: true);

            Equal(2, dataSet.Items.Count);
            True(dataSet.Items[0].PrimaryImageBytes != null && dataSet.Items[0].SecondaryImageBytes != null, "2-image issue carries primary + secondary bytes");
            True(dataSet.Items[1].PrimaryImageBytes != null && dataSet.Items[1].SecondaryImageBytes == null, "1-image issue has null secondary bytes");

            var optOn = new ReportOptions
            {
                ProjectName = "Before/After Pair Report",
                Template = ReportTemplateStyle.MeetingCards,
                IncludeImages = true,
                IncludeBeforeAfterImages = true
            };
            var htmlOn = BIMIssueManager.AddIn.Infrastructure.Reporting.IssueReportHtmlBuilder.BuildHtml(optOn, dataSet);
            True(htmlOn.Contains("class=\"ba-pair\""), "HTML renders Before/After pair container");
            True(htmlOn.Contains("ba-before") && htmlOn.Contains("ba-after"), "HTML renders Before and After tags");
            True(htmlOn.Contains("class=\"issue-thumb\""), "1-image issue falls back to single issue-thumb");

            var optOff = new ReportOptions
            {
                ProjectName = "Single Thumb Report",
                Template = ReportTemplateStyle.MeetingCards,
                IncludeImages = true,
                IncludeBeforeAfterImages = false
            };
            var htmlOff = BIMIssueManager.AddIn.Infrastructure.Reporting.IssueReportHtmlBuilder.BuildHtml(optOff, dataSet);
            True(!htmlOff.Contains("class=\"ba-pair\""), "Before/After pair omitted when option is unchecked");
        }

        private static void TestMeetingPresenterFormAndNewLocKeys()
        {
            var saved = Loc.GetCurrentSettings().Clone();
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var ls = saved.Clone();
                        ls.Language = lang;
                        Loc.ApplySettings(ls, persist: false);

                        foreach (var key in new[]
                        {
                            "Compare.Button", "Compare.Tip", "Compare.SideBySide", "Compare.WipeSlider",
                            "Compare.BeforeTag", "Compare.AfterTag", "Compare.ApproveClose", "Compare.ReportOption",
                            "Presenter.Button", "Presenter.Tip", "Presenter.WindowTitle", "Presenter.MenuStart",
                            "Presenter.MenuFromHere", "Presenter.Prev", "Presenter.Next", "Presenter.AutoIsolate",
                            "Presenter.SkipClosed", "Presenter.PostMinute", "Presenter.CompareImages",
                            "AutoVerify.BannerText", "AutoVerify.ReviewButton", "AutoVerify.DismissButton",
                            "AutoVerify.MenuVerify", "AutoVerify.WindowTitle", "AutoVerify.CloseSelected", "AutoVerify.PermLocked"
                        })
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && val != key, $"Loc key '{key}' exists for {lang}");
                        }
                    }

                    Loc.ApplySettings(saved, persist: false);

                    var baseUtc = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
                    var open1 = new Issue(Guid.NewGuid(), "Issue Open 1", "First", IssueStatus.Open, IssuePriority.High, null,
                        baseUtc, baseUtc, IssueSourceType.Manual, null, null, null, null, null, 1, null, null, null, null, null, null, null, true, null, null);
                    var closed2 = new Issue(Guid.NewGuid(), "Issue Closed 2", "Second", IssueStatus.Closed, IssuePriority.Normal, null,
                        baseUtc, baseUtc, IssueSourceType.Manual, null, null, null, null, null, 2, null, null, null, null, null, null, null, true, null, null);
                    var open30 = new Issue(Guid.NewGuid(), "Issue Open 30", "Latest locked", IssueStatus.InReview, IssuePriority.Low, null,
                        baseUtc, baseUtc, IssueSourceType.Manual, null, null, null, null, null, 30, null, null, null, null, null, null, null, true, null, null);
                    // Feed descending newest-first order (mirroring DockPane default sort) and verify Presenter starts at ISSUE-001.
                    var list = new List<Issue> { open30, closed2, open1 };
                    var posted = new List<(Guid id, string note)>();

                    using (var presenter = new MeetingPresenterForm(
                        () => list,
                        (issue, iso) => { },
                        issue => { },
                        issue => issue.Id != open30.Id,
                        (issue, st) => true,
                        (issue, note) => { posted.Add((issue.Id, note)); return true; },
                        issue => 0,
                        issue => { },
                        () => false,
                        startIssueId: null))
                    {
                        presenter.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                        presenter.Location = new System.Drawing.Point(-2000, -2000);
                        presenter.Show();
                        Equal(open1.Id, presenter.CurrentIssueForTest.Id);
                        True(!presenter.SkipClosedCheckBoxForTest.Checked, "SkipClosed defaults off so all filtered issues appear");
                        True(presenter.StatusComboBoxForTest.Enabled, "Allowed issue enables status dropdown");

                        foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                        {
                            var ls = saved.Clone();
                            ls.Language = lang;
                            Loc.ApplySettings(ls, persist: false);
                            presenter.ApplyLocalization();
                            foreach (var w in new[] { 720, 580 })
                            {
                                presenter.ClientSize = new System.Drawing.Size(w, 290);
                                presenter.PerformLayout();
                                True(presenter.AutoIsolateCheckBoxForTest.Right <= presenter.AutoIsolateCheckBoxForTest.Parent.ClientSize.Width,
                                    $"AutoIsolate fits at width {w} ({lang})");
                                True(presenter.SkipClosedCheckBoxForTest.Right <= presenter.SkipClosedCheckBoxForTest.Parent.ClientSize.Width,
                                    $"SkipClosed fits cleanly without clipping at width {w} ({lang})");
                            }
                        }

                        Loc.ApplySettings(saved, persist: false);
                        presenter.ApplyLocalization();

                        presenter.NextForTest();
                        Equal(closed2.Id, presenter.CurrentIssueForTest.Id);

                        presenter.NextForTest();
                        Equal(open30.Id, presenter.CurrentIssueForTest.Id);
                        True(!presenter.StatusComboBoxForTest.Enabled, "Permission-locked issue disables status dropdown");

                        presenter.SkipClosedCheckBoxForTest.Checked = true;
                        presenter.PrevForTest();
                        Equal(open1.Id, presenter.CurrentIssueForTest.Id);

                        presenter.JumpToIssue(open30.Id, triggerNavigate: false);
                        Equal(open30.Id, presenter.CurrentIssueForTest.Id);

                        True(presenter.PostMinuteForTest("Verified in weekly coordination meeting"), "Posts non-empty minute");
                        Equal(1, posted.Count);
                        Equal(open30.Id, posted[0].id);
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    Loc.ApplySettings(saved, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (threadError != null) throw new Exception("MeetingPresenterForm STA test failed", threadError);
        }

        private static void TestWeeklyKpiAnalyticsAndMeetingPackSheet(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var saved = Loc.GetCurrentSettings();
            try
            {
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "kpi-settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English }, persist: false);

                var nowUtc = new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc);
                var members = new List<TeamMemberEntry>
                {
                    new TeamMemberEntry { DisplayName = "Somchai", DisciplineCode = "MEP", Role = "MEP Coordinator" },
                    new TeamMemberEntry { DisplayName = "Wichai", DisciplineCode = "ST", Role = "Structural Engineer" }
                };

                var mepClosed = new Issue(
                    Guid.NewGuid(), "Duct Clash Fixed", "", IssueStatus.Closed, IssuePriority.High, "Somchai",
                    nowUtc.AddDays(-12), nowUtc.AddDays(-7), IssueSourceType.Clash, "clash-001", null, null, null, null, 0,
                    null, null, null, null, null, null, null, true, null, null,
                    createdBy: "Coordinator", updatedBy: "Somchai", closedBy: "Coordinator", closedAtUtc: nowUtc.AddDays(-7));
                var mepOverdue = new Issue(
                    Guid.NewGuid(), "Chilled Pipe Overdue", "", IssueStatus.Open, IssuePriority.Critical, "Somchai",
                    nowUtc.AddDays(-15), nowUtc.AddDays(-14), IssueSourceType.Clash, "clash-002", null,
                    dueDate: nowUtc.AddDays(-3).Date, issueNumber: 0, isPublished: true);
                var strOpen = new Issue(
                    Guid.NewGuid(), "Beam Sleeve Pending", "", IssueStatus.InReview, IssuePriority.Normal, "Wichai",
                    nowUtc.AddDays(-4), nowUtc.AddDays(-2), IssueSourceType.Manual, null, null,
                    dueDate: nowUtc.AddDays(5).Date, issueNumber: 0, isPublished: true);
                var draftExcluded = new Issue(
                    Guid.NewGuid(), "Local Draft", "", IssueStatus.Open, IssuePriority.Low, "Somchai",
                    nowUtc.AddDays(-1), nowUtc.AddDays(-1), isPublished: false);

                scope.Database.Add(mepClosed);
                scope.Database.Add(mepOverdue);
                scope.Database.Add(strOpen);
                scope.Database.Add(draftExcluded);

                var report = IssueKpiAnalytics.Compute(
                    new[] { mepClosed, mepOverdue, strOpen, draftExcluded },
                    members,
                    weeks: 8,
                    referenceUtc: nowUtc);
                Equal(8, report.WeeklyBuckets.Count);
                Equal(3, report.OpenedInPeriod);
                Equal(1, report.ClosedInPeriod);
                Equal(1, report.OverdueActiveCount);
                True(report.AverageTurnaroundDays >= 4.9 && report.AverageTurnaroundDays <= 5.1, "5-day turnaround computed cleanly");
                Equal(2, report.DisciplineRows.Count);

                var mepOnly = IssueKpiAnalytics.Compute(
                    new[] { mepClosed, mepOverdue, strOpen, draftExcluded },
                    members,
                    weeks: 8,
                    disciplineFilter: "MEP",
                    referenceUtc: nowUtc);
                Equal(2, mepOnly.OpenedInPeriod);
                Equal(1, mepOnly.ClosedInPeriod);

                var src = new MeetingBuildingSource
                {
                    BuildingCode = "B1",
                    IsActiveDocument = true,
                    DatabasePath = scope.Database.DatabasePath,
                    Included = true
                };
                var ds = MeetingPackDataBuilder.BuildDataset(
                    new MeetingPackProfile { ProjectName = "KPI Pack", IncludeDrafts = false, Buildings = { src } },
                    scope.Database,
                    null);
                var xlsxPath = Path.Combine(scope.Root, "KPI_Pack.xlsx");
                new MeetingPackExcelService().ExportWorkbook(ds, xlsxPath);
                True(File.Exists(xlsxPath), "KPI Meeting Pack workbook created");

                using (var zip = ZipFile.OpenRead(xlsxPath))
                {
                    using (var wbReader = new StreamReader(zip.GetEntry("xl/workbook.xml").Open()))
                    {
                        True(wbReader.ReadToEnd().Contains("Weekly KPI Trend"), "Workbook defines Sheet 6 Weekly KPI Trend");
                    }

                    var sheet6 = zip.GetEntry("xl/worksheets/sheet6.xml");
                    True(sheet6 != null, "sheet6.xml exists in Meeting Pack workbook");
                    using (var s6Reader = new StreamReader(sheet6.Open()))
                    {
                        var xml = s6Reader.ReadToEnd();
                        True(xml.Contains("Weekly Coordination Trend"), "Sheet 6 contains KPI banner title");
                    }
                }
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestActionDigestAndSplitExcel(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var saved = Loc.GetCurrentSettings();
            try
            {
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "digest-settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.Thai }, persist: false);

                var refDate = new DateTime(2026, 11, 20);
                var members = new List<TeamMemberEntry>
                {
                    new TeamMemberEntry { DisplayName = "Somchai", DisciplineCode = "MEP" },
                    new TeamMemberEntry { DisplayName = "Wichai", DisciplineCode = "ST" }
                };

                var overdue = new Issue("Duct clash L02", "", IssueStatus.Open, IssuePriority.High, assignee: "Somchai", dueDate: refDate.AddDays(-2), location: "Corridor");
                overdue.AssignIssueNumber(1);
                var inReview = new Issue("Sleeve L03", "", IssueStatus.InReview, IssuePriority.Normal, assignee: "Wichai", dueDate: refDate.AddDays(10));
                inReview.AssignIssueNumber(2);
                var dueSoon = new Issue("Unassigned ceiling check", "", IssueStatus.Open, IssuePriority.Low, assignee: string.Empty, dueDate: refDate.AddDays(1));
                dueSoon.AssignIssueNumber(3);
                var closed = new Issue("Already fixed", "", IssueStatus.Closed, IssuePriority.Normal, assignee: "Somchai", dueDate: refDate.AddDays(-5));
                closed.AssignIssueNumber(4);

                var allIssues = new[] { overdue, inReview, dueSoon, closed };
                var thDigest = ActionDigestBuilder.BuildText(
                    allIssues,
                    members,
                    new ActionDigestOptions { GroupBy = ActionDigestGroupBy.Assignee, ModelName = "PSC_B14" },
                    referenceLocalDate: refDate);
                True(thDigest.Contains("Somchai [MEP]") && thDigest.Contains("ISSUE-001"), "Thai digest lists Somchai overdue issue");
                True(thDigest.Contains("ISSUE-002") && thDigest.Contains("ISSUE-003"), "Thai digest lists InReview and DueSoon");
                True(!thDigest.Contains("ISSUE-004"), "Closed issue excluded from Action Digest");

                var discDigest = ActionDigestBuilder.BuildText(
                    allIssues,
                    members,
                    new ActionDigestOptions { GroupBy = ActionDigestGroupBy.Discipline, ModelName = "PSC_B14" },
                    referenceLocalDate: refDate);
                True(discDigest.Contains("MEP") && discDigest.Contains("ST"), "Discipline digest groups by discipline code");

                var outDir = Path.Combine(scope.Root, "split_out");
                var exportedCount = ActionDigestForm.ExportSplitExcelToFolder(
                    outDir,
                    allIssues,
                    members,
                    "PSC_B14.nwf",
                    ActionDigestGroupBy.Assignee,
                    includeDrafts: false,
                    imageService: null,
                    customFields: null,
                    latestCommentsByIssueId: null);
                Equal(3, exportedCount);
                Equal(3, Directory.GetFiles(outDir, "*.xlsx").Length);
                Equal(0, Directory.GetFiles(outDir, "*.tmp").Length);
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestMentionParserAndPopoverMentionsTab()
        {
            var members = new List<TeamMemberEntry>
            {
                new TeamMemberEntry
                {
                    DisplayName = "Thanakorn Boonlar",
                    Email = "somchai@company.com",
                    DisciplineCode = "BIM",
                    WindowsUser = "CORP\\thanakorn"
                },
                new TeamMemberEntry
                {
                    DisplayName = "Somchai",
                    Email = "somchai@company.com",
                    DisciplineCode = "MEP",
                    WindowsUser = "CORP\\somchai"
                }
            };

            True(MentionParser.IsUserMentioned("Please verify @Somchai before 17:00", new[] { "Somchai" }, members), "Single-word @Somchai detected");
            True(MentionParser.IsUserMentioned("Checking with @Thanakorn Boonlar now", new[] { "CORP\\thanakorn" }, members), "Multi-word @DisplayName resolved via Windows user");
            True(MentionParser.IsUserMentioned("Ping @MEP team", new[] { "Somchai" }, members), "@DisciplineCode tag detected");
            True(!MentionParser.IsUserMentioned("Send email to somchai@company.com today", new[] { "Somchai" }, members), "Email address does not false-trigger @Mention");
            True(!MentionParser.IsUserMentioned("Assign @Wichai only", new[] { "Somchai" }, members), "Other teammate tag returns false");

            var tempFile = Path.Combine(Path.GetTempPath(), "bim_mention_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var store = new BIMIssueManager.AddIn.Infrastructure.Activity.ActivityReadStateStore("mention-test", tempFile, DateTime.UtcNow.AddDays(-5));
                var issue1 = new Issue("Issue Mentioned", "", IssueStatus.Open, IssuePriority.High);
                var issue2 = new Issue("Issue General", "", IssueStatus.InProgress, IssuePriority.Normal);
                var actMention = new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue1.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue1.Title,
                    CurrentStatus = IssueStatus.Open,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.CommentAdded,
                    Actor = "Wichai",
                    CommentBody = "รบกวน @Somchai เช็กระยะเคลียร์ครับ",
                    OccurredAtUtc = DateTime.UtcNow.AddMinutes(-5)
                };
                var actPlain = new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue2.Id,
                    IssueNumber = 2,
                    IssueDisplayId = "ISSUE-002",
                    IssueTitle = issue2.Title,
                    CurrentStatus = IssueStatus.InProgress,
                    CurrentPriority = IssuePriority.Normal,
                    Kind = TeamActivityKind.CommentAdded,
                    Actor = "Niran",
                    CommentBody = "Updated height only",
                    OccurredAtUtc = DateTime.UtcNow.AddMinutes(-20)
                };

                Exception threadError = null;
                var sta = new System.Threading.Thread(() =>
                {
                    try
                    {
                        using var tb = new System.Windows.Forms.TextBox { Width = 280 };
                        using var helper = new MentionAutocompleteHelper(tb);
                        True(!helper.IsPopupOpen, "Mention popup starts closed");

                        using var pop = new ActivityNotificationPopoverControl();
                        pop.CreateControl();
                        pop.Bind(new[] { actMention, actPlain }, new[] { issue1, issue2 }, store, new[] { "Somchai" });
                        Equal(2, pop.VisibleCardCount);
                        Equal(1, pop.MentionCardCount);
                        pop.SimulateSelectMentionsTab();
                        True(pop.IsMentionsTabActive, "@Mentions tab activated");
                        Equal(1, pop.VisibleCardCount);
                        using var bmp = new System.Drawing.Bitmap(pop.Width, pop.Height);
                        pop.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, pop.Width, pop.Height));
                    }
                    catch (Exception ex)
                    {
                        threadError = ex;
                    }
                });
                sta.SetApartmentState(System.Threading.ApartmentState.STA);
                sta.Start();
                sta.Join();
                if (threadError != null) throw new Exception("Popover @Mentions STA test failed", threadError);
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }
        }

        private static void TestClashAutoAssignRulesAndTeamDirectorySync(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            try
            {
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "rules-settings.xml");
                var syncDir = Path.Combine(scope.Root, "onedrive-channel");
                Directory.CreateDirectory(syncDir);

                var rules = new List<ClashAutoAssignRule>
                {
                    new ClashAutoAssignRule { IsActive = false, Pattern = "STR vs MEP", Assignee = "DisabledPerson", DefaultPriority = IssuePriority.Low },
                    new ClashAutoAssignRule { IsActive = true, Pattern = "STR vs MEP|DUCT vs BEAM", Assignee = "Somchai", DefaultPriority = IssuePriority.Critical },
                    new ClashAutoAssignRule { IsActive = true, Pattern = "ARC|WALL", Assignee = "Niran", DefaultPriority = null }
                };

                var m1 = ClashAutoAssignMatcher.Match("01_Duct vs Beam_L03", rules);
                True(m1 != null && m1.Assignee == "Somchai" && m1.DefaultPriority == IssuePriority.Critical, "Matches active pipe pattern and skips disabled rule");
                var m2 = ClashAutoAssignMatcher.Match("02_ARC Partition", rules);
                True(m2 != null && m2.Assignee == "Niran" && !m2.DefaultPriority.HasValue, "Matches ARC rule with null Priority");
                True(ClashAutoAssignMatcher.Match("03_Site Drainage", rules) == null, "Unmatched test returns null");

                TeamDirectoryService.SaveAutoAssignRules(rules, syncDir);
                var reloaded = TeamDirectoryService.Load(syncDir);
                Equal(3, reloaded.AutoAssignRules.Count);
                Equal("Somchai", reloaded.AutoAssignRules[1].Assignee);
                Equal(IssuePriority.Critical, reloaded.AutoAssignRules[1].DefaultPriority);
                True(!reloaded.AutoAssignRules[2].DefaultPriority.HasValue, "Null DefaultPriority survives JSON round-trip");

                // Legacy JSON without autoAssignRules key remains backward compatible.
                var legacy = TeamDirectoryService.DeserializeJson("{\"schema\":\"team-directory-sync/v2\",\"revision\":2,\"members\":[]}");
                True(legacy != null && legacy.AutoAssignRules != null && legacy.AutoAssignRules.Count == 0, "Legacy JSON missing autoAssignRules deserializes cleanly");
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
            }
        }

        private static void TestPart2NewLocKeysAndDashboardTrend()
        {
            var saved = Loc.GetCurrentSettings().Clone();
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var ls = saved.Clone();
                        ls.Language = lang;
                        Loc.ApplySettings(ls, persist: false);

                        foreach (var key in new[]
                        {
                            "Kpi.TabOverview", "Kpi.TabTrend", "Kpi.Range4W", "Kpi.Range8W", "Kpi.ChartTitle",
                            "RevitNew.Button", "RevitNew.WindowTitle", "RevitNew.CreateButton", "RevitNew.DraftCheck",
                            "Digest.MenuActionDigest", "Digest.MenuSplitExcel", "Digest.CopyButton", "Digest.SplitExcelButton",
                            "Mention.PopoverTab", "Mention.Badge", "Mention.PopupHeader",
                            "AutoAssign.RulesButton", "AutoAssign.WindowTitle", "AutoAssign.ColPattern"
                        })
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && val != key, $"Loc key '{key}' exists for {lang}");
                        }
                    }

                    Loc.ApplySettings(saved, persist: false);
                    var sampleIssues = new[]
                    {
                        new Issue("Trend Open", "", IssueStatus.Open, IssuePriority.High, assignee: "Somchai"),
                        new Issue("Trend Closed", "", IssueStatus.Closed, IssuePriority.Normal, assignee: "Wichai")
                    };
                    using (var dash = new DashboardForm(sampleIssues, "Demo_Model"))
                    {
                        dash.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                        dash.Location = new System.Drawing.Point(-2000, -2000);
                        dash.Show();
                        dash.SwitchToKpiTabForTest(true, weeks: 8);
                        True(dash.IsKpiModeForTest, "Dashboard switches to Weekly Trend & KPI mode");
                        using var bmp = new System.Drawing.Bitmap(980, 720);
                        dash.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 980, 720));
                    }
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    Loc.ApplySettings(saved, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (threadError != null) throw new Exception("Part 2 Loc & Dashboard Trend STA test failed", threadError);
        }

        private static void TestHybridDisciplineWatcherResolverAndPermissions()
        {
            True(WatcherDisciplineResolver.TryParseGroupToken("[mep]", out var mepCode) && mepCode == "MEP", "Parses bracket [mep] -> MEP");
            True(WatcherDisciplineResolver.TryParseGroupToken("@st", out var stCode) && stCode == "ST", "Parses @st -> ST");
            True(WatcherDisciplineResolver.TryParseGroupToken("[all-mep]", out var allMepCode) && allMepCode == "ALL-MEP", "Parses [all-mep]");
            True(!WatcherDisciplineResolver.TryParseGroupToken("somchai@mep.com", out _), "Rejects email containing @ and dot");
            True(!WatcherDisciplineResolver.TryParseGroupToken("@somchai.mep", out _), "Rejects dotted @handle");

            var normalized = WatcherDisciplineResolver.NormalizeWatchersWithGroups(
                new[] { "@mep", "[MEP]", "  Thanakorn Boonlar  ", "thanakorn boonlar", "[ar]" });
            Equal(3, normalized.Count);
            Equal("[MEP]", normalized[0]);
            Equal("Thanakorn Boonlar", normalized[1]);
            Equal("[AR]", normalized[2]);

            var members = new List<TeamMemberEntry>
            {
                new TeamMemberEntry { DisplayName = "Thanakorn Boonlar", Email = "thanakbo@cn-thai.co.th", DisciplineCode = "BIM", IsAdmin = true },
                new TeamMemberEntry { DisplayName = "Somchai K.", Email = "somchai.k@cn-thai.co.th", DisciplineCode = "ME" },
                new TeamMemberEntry { DisplayName = "Suda P.", Email = "suda.p@cn-thai.co.th", DisciplineCode = "MEP" },
                new TeamMemberEntry { DisplayName = "Kittipong M.", Email = "kittipong.m@cn-thai.co.th", DisciplineCode = "PL" },
                new TeamMemberEntry { DisplayName = "Wichai S.", Email = "wichai.s@cn-thai.co.th", DisciplineCode = "ST" }
            };

            var mepIssue = new Issue("Pipe vs Beam", assignee: "Wichai S.", watchers: new[] { "[MEP]", "[AR]" });
            var allMepIssue = new Issue("All MEP Issue", assignee: "Wichai S.", watchers: new[] { "[ALL-MEP]" });
            var adminIssue = new Issue("Admin Governance", assignee: "Wichai S.", watchers: new[] { "[ADMINS]" });

            // Existing + dynamically added MEP members resolve as Watcher while non-MEP stays None.
            Equal(IssueParticipantRole.Watcher, RevitCoordinateMath.GetUserIssueRole(mepIssue, members, false, "Suda P."));
            True(RevitCoordinateMath.CanAttachMediaInRevit(IssueParticipantRole.Watcher, false), "Discipline Watcher can attach media in Revit");
            True(!RevitCoordinateMath.CanChangeStatusInRevit(IssueParticipantRole.Watcher, false), "Discipline Watcher status stays locked in Revit");
            True(!RevitCoordinateMath.CanChangeStatusInNavisworks(false, mepIssue, "Suda P."), "Discipline Watcher cannot bypass Navisworks status lock");

            // [ALL-MEP] covers ME, MEP, PL, EE, FP; [ADMINS] covers IsAdmin.
            Equal(IssueParticipantRole.Watcher, RevitCoordinateMath.GetUserIssueRole(allMepIssue, members, false, "Kittipong M."));
            Equal(IssueParticipantRole.None, RevitCoordinateMath.GetUserIssueRole(allMepIssue, members, false, "Thanakorn Boonlar"));
            Equal(IssueParticipantRole.Watcher, RevitCoordinateMath.GetUserIssueRole(adminIssue, members, false, "Thanakorn Boonlar"));

            // Hybrid Expand preserves 0-member [AR] tag while expanding [ALL-MEP] to concrete members.
            var expanded = WatcherDisciplineResolver.ExpandGroupTokensToMembers(
                new[] { "[ALL-MEP]", "[AR]" },
                WatcherDisciplineResolver.AllMepGroupCode,
                members);
            True(expanded.Contains("[AR]"), "0-member [AR] tag survives expand");
            True(!expanded.Contains("[ALL-MEP]"), "Expanded super-group tag is replaced by member names");
            True(expanded.Contains("Somchai K.") && expanded.Contains("Suda P.") && expanded.Contains("Kittipong M."),
                "All MEP sub-team members are present after expand");

            // Removing one member after Hybrid expand revokes only that member's Watcher role.
            var shrunk = expanded.Where(w => !string.Equals(w, "Kittipong M.", StringComparison.OrdinalIgnoreCase)).ToList();
            var expandedIssue = new Issue("Expanded MEP", assignee: "Wichai S.", watchers: shrunk);
            Equal(IssueParticipantRole.Watcher, RevitCoordinateMath.GetUserIssueRole(expandedIssue, members, false, "Somchai K."));
            Equal(IssueParticipantRole.None, RevitCoordinateMath.GetUserIssueRole(expandedIssue, members, false, "Kittipong M."));

            // Filter matching: both discipline tag filter & person filter.
            var filterByMep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "[MEP]" };
            var filterByAllMepPerson = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Kittipong M." };
            True(WatcherDisciplineResolver.MatchesWatcherFilterSelection(mepIssue, filterByMep, members), "Tag filter [MEP] matches [MEP] issue");
            True(WatcherDisciplineResolver.MatchesWatcherFilterSelection(allMepIssue, filterByMep, members), "Tag filter [MEP] matches [ALL-MEP] issue");
            True(WatcherDisciplineResolver.MatchesWatcherFilterSelection(expandedIssue, filterByMep, members), "Tag filter [MEP] matches explicit MEP member issue");
            True(WatcherDisciplineResolver.MatchesWatcherFilterSelection(allMepIssue, filterByAllMepPerson, members), "Person filter matches via [ALL-MEP] tag");

            // Tooltip output summarizes populated & empty group tags.
            var tip = WatcherDisciplineResolver.FormatWatchersTooltip(mepIssue.Watchers, members);
            True(tip.Contains("[MEP] (1): Suda P.") && tip.Contains("[AR] (0"), "Tooltip shows member count and waiting state: " + tip);

            // Localization + STA Picker Menu smoke test (Disciplines + Expand submenu + Members + Clear).
            var saved = Loc.GetCurrentSettings().Clone();
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var tempRoot = Path.Combine(Path.GetTempPath(), "BimmWatcherPickerTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            Exception threadError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    AppSettingsService.CustomSettingsFilePath = Path.Combine(tempRoot, "settings.xml");
                    TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                        new TeamDirectoryDocument { Members = members },
                        tempRoot,
                        "TestAdmin");

                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var ls = saved.Clone();
                        ls.Language = lang;
                        Loc.ApplySettings(ls, persist: false);
                        foreach (var key in new[]
                        {
                            "WatcherPicker.SectionDisciplines",
                            "WatcherPicker.MoreEmptyDisciplines",
                            "WatcherPicker.SectionQuickGroups",
                            "WatcherPicker.AllMepLabel",
                            "WatcherPicker.AdminsLabel",
                            "WatcherPicker.ExpandSubmenu",
                            "WatcherPicker.ExpandAllSelected",
                            "WatcherPicker.SectionMembers",
                            "WatcherPicker.ClearAll",
                            "WatcherPicker.WaitingForMembers",
                            "RevitNew.WatchersLabel"
                        })
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && val != key, $"Loc key '{key}' exists for {lang}");
                        }
                    }

                    using var hostForm = new System.Windows.Forms.Form
                    {
                        StartPosition = System.Windows.Forms.FormStartPosition.Manual,
                        Location = new System.Drawing.Point(-2200, -2200),
                        Size = new System.Drawing.Size(320, 120)
                    };
                    var anchorBtn = TeamDirectoryPickerHelper.CreatePickButton();
                    hostForm.Controls.Add(anchorBtn);
                    hostForm.Show();

                    System.Windows.Forms.ContextMenuStrip menu = null;
                    var currentText = "[AR]";
                    TeamDirectoryPickerHelper.ShowMultiMemberPicker(
                        ref menu,
                        anchorBtn,
                        () => currentText,
                        updated => currentText = updated,
                        new[] { "External Guest" },
                        tempRoot);
                    True(menu != null && menu.Items.Count > 5, "Hybrid picker menu built sections and items");
                    var expandSub = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                        .FirstOrDefault(i => i.DropDownItems.Count > 0 && i.Text == Loc.Get("WatcherPicker.ExpandSubmenu"));
                    True(expandSub != null, "Hybrid picker includes Expand Discipline Tag submenu");
                    var stItem = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>()
                        .FirstOrDefault(i => i.Text.StartsWith("[ST]", StringComparison.OrdinalIgnoreCase));
                    True(stItem != null, "Hybrid picker lists populated [ST] discipline");
                    stItem.PerformClick();
                    True(currentText.Contains("[ST]") && currentText.Contains("[AR]"), "Clicking [ST] appends [ST] alongside [AR]: " + currentText);
                    menu.Close();
                    menu.Dispose();
                }
                catch (Exception ex)
                {
                    threadError = ex;
                }
                finally
                {
                    AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                    Loc.ApplySettings(saved, persist: false);
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            try { Directory.Delete(tempRoot, true); } catch { }
            if (threadError != null) throw new Exception("Hybrid watcher picker test failed", threadError);
        }

        private static void TestHybridDisciplineWatcherSqliteAndBimsyncRoundTrip(Scope scope)
        {
            var channelDir = Path.Combine(scope.Root, "OneDrive", "HybridWatchersProject");
            var keyNw = @"C:\Projects\HybridCoord.nwf";
            var keyRvt = @"C:\Projects\HybridArch.rvt";

            using var dbNw = CreatePeerDatabase(scope.Root, "nw_hyb", keyNw);
            using var dbRvt = CreatePeerDatabase(scope.Root, "rvt_hyb", keyRvt);

            var expectedWatchers = new[] { "[MEP]", "[AR]", "[ALL-MEP]", "Thanakorn Boonlar" };
            var issue = new Issue(
                "Chilled Water Pipe vs Beam",
                "Verify ceiling clearance",
                IssueStatus.Open,
                IssuePriority.High,
                "Wichai S.",
                watchers: expectedWatchers);
            dbNw.Add(issue);

            var meta = OneDriveSyncChannelStore.CreateOrOpenChannel(channelDir, "Hybrid Watchers Project", CoordinateSystemMode.Shared, "Coord");
            var bindingNw = new OneDriveSyncBinding
            {
                DatabaseId = dbNw.Owner.DatabaseId.ToString("D"),
                ModelKeyHash = dbNw.ModelKeyHash,
                ChannelId = meta.ChannelId,
                FolderPath = channelDir,
                AutoSyncEnabled = false,
                CoordinateMode = meta.CoordinateMode
            };
            var bindingRvt = new OneDriveSyncBinding
            {
                DatabaseId = dbRvt.Owner.DatabaseId.ToString("D"),
                ModelKeyHash = dbRvt.ModelKeyHash,
                ChannelId = meta.ChannelId,
                FolderPath = channelDir,
                AutoSyncEnabled = false,
                CoordinateMode = meta.CoordinateMode
            };

            System.Threading.Thread.Sleep(25);
            using var coordNw = new OneDriveAutoSyncCoordinator(dbNw, Sync(dbNw), bindingNw, keyNw, "HybridCoord.nwf", null, false);
            True(coordNw.PushPendingNow(true), "Navisworks peer pushed Hybrid discipline watchers package");

            System.Threading.Thread.Sleep(25);
            using var coordRvt = new OneDriveAutoSyncCoordinator(dbRvt, Sync(dbRvt), bindingRvt, keyRvt, "HybridArch.rvt", null, false);
            var pull = coordRvt.PullPendingNow();
            True(string.IsNullOrWhiteSpace(pull.ErrorMessage), "Revit peer pulled cleanly: " + pull.ErrorMessage);
            Equal(1, pull.AddedCount);

            var syncedIssue = dbRvt.GetAll().Single(i => i.Id == issue.Id);
            Equal(4, syncedIssue.Watchers.Count);
            Equal("[MEP]", syncedIssue.Watchers[0]);
            Equal("[AR]", syncedIssue.Watchers[1]);
            Equal("[ALL-MEP]", syncedIssue.Watchers[2]);
            Equal("Thanakorn Boonlar", syncedIssue.Watchers[3]);
        }

        private static void TestCrossSystemWatcherChannelIsolationAndActivityMentions(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var prevTemplatesPath = BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.CustomTemplatesFilePath;
            try
            {
                var channelA = Path.Combine(scope.Root, "OneDrive_ChA");
                var channelB = Path.Combine(scope.Root, "OneDrive_ChB");
                Directory.CreateDirectory(channelA);
                Directory.CreateDirectory(channelB);

                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "ch-isolation-settings.xml");
                var membersA = new List<TeamMemberEntry>
                {
                    new TeamMemberEntry
                    {
                        DisplayName = "Somchai K.",
                        Email = "somchai@cn-thai.co.th",
                        DisciplineCode = "MEP",
                        Role = "MEP Coordinator",
                        IsAdmin = false
                    }
                };
                TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                    new TeamDirectoryDocument { Members = membersA },
                    channelA,
                    "CoordA");
                TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                    new TeamDirectoryDocument
                    {
                        Members =
                        {
                            new TeamMemberEntry
                            {
                                DisplayName = "Anan ST",
                                Email = "anan@cn-thai.co.th",
                                DisciplineCode = "ST",
                                Role = "Structural Engineer"
                            }
                        }
                    },
                    channelB,
                    "CoordB");

                // 1. CanonicalizeWatchers normalizes @mep/[ar] -> [MEP]/[AR] and resolves emails -> DisplayName.
                var canon = WatcherDisciplineResolver.ParseAndCanonicalizeWatchers(
                    "@mep; [ar]; somchai@cn-thai.co.th; [MEP]",
                    membersA);
                Equal(3, canon.Count);
                Equal("[MEP]", canon[0]);
                Equal("[AR]", canon[1]);
                Equal("Somchai K.", canon[2]);

                // 2. Point Local cache to channelB so Popover & ActivityForm prove they truly use teamSyncFolder (channelA).
                TeamDirectoryService.Load(channelB);

                // Point settings sync folder temporarily to channelA only for Template/Excel default loader check, then reset.
                var chASettings = new AppSettings();
                AppSettingsService.Save(chASettings);
                var tplPath = Path.Combine(scope.Root, "watchers-tpl.xml");
                File.WriteAllText(
                    tplPath,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                    + "<IssueTemplates><Template Id=\"" + Guid.NewGuid().ToString("D") + "\">"
                    + "<Name>MEP Template</Name>"
                    + "<DefaultWatchers>@mep; [ar]; Somchai K.</DefaultWatchers>"
                    + "</Template></IssueTemplates>");
                var tpls = BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.ImportFromFile(tplPath);
                Equal(1, tpls.Count);
                Equal("[MEP]", tpls[0].DefaultWatchers[0]);
                Equal("[AR]", tpls[0].DefaultWatchers[1]);
                Equal("Somchai K.", tpls[0].DefaultWatchers[2]);

                // 3. Excel import preview normalizes @mep & [ar] watchers.
                var exPath = Path.Combine(scope.Root, "watchers-import.xlsx");
                using (var fs = new FileStream(exPath, FileMode.Create, FileAccess.ReadWrite))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    WriteZipText(zip, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
                    WriteZipText(zip, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    WriteZipText(zip, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Issues\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
                    WriteZipText(zip, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                    WriteZipText(zip, "xl/worksheets/sheet1.xml",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                        + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                        + "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Title</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>Description</t></is></c><c r=\"C1\" t=\"inlineStr\"><is><t>Status</t></is></c><c r=\"D1\" t=\"inlineStr\"><is><t>Priority</t></is></c><c r=\"E1\" t=\"inlineStr\"><is><t>Assignee</t></is></c><c r=\"F1\" t=\"inlineStr\"><is><t>SourceType</t></is></c><c r=\"G1\" t=\"inlineStr\"><is><t>SourceReference</t></is></c><c r=\"H1\" t=\"inlineStr\"><is><t>Watchers</t></is></c></row>"
                        + "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>Duct Routing</t></is></c><c r=\"B2\" t=\"inlineStr\"><is><t>Check clearance</t></is></c><c r=\"C2\" t=\"inlineStr\"><is><t>Open</t></is></c><c r=\"D2\" t=\"inlineStr\"><is><t>Normal</t></is></c><c r=\"E2\" t=\"inlineStr\"><is><t></t></is></c><c r=\"F2\" t=\"inlineStr\"><is><t>Manual</t></is></c><c r=\"G2\" t=\"inlineStr\"><is><t></t></is></c><c r=\"H2\" t=\"inlineStr\"><is><t>@mep; [ar]; @MEP</t></is></c></row>"
                        + "</sheetData></worksheet>");
                }
                var excelPreview = new IssueExcelService().ReadImportPreview(exPath, Array.Empty<Issue>()).Single();
                True(excelPreview.IsImportable, "Excel row with @mep; [ar] imports cleanly");
                Equal(2, excelPreview.Issue.Watchers.Count);
                Equal("[MEP]", excelPreview.Issue.Watchers[0]);
                Equal("[AR]", excelPreview.Issue.Watchers[1]);

                // 4. ActivityNotificationPopover & TeamActivityForm channel isolation + @Mentions filter/badge.
                var issueMention = new Issue("Pipe Elevation @MEP", assignee: "Wichai");
                var issueOther = new Issue("Slab Thickness", assignee: "Wichai");
                var activities = new List<TeamActivityItem>
                {
                    new TeamActivityItem
                    {
                        ActivityId = Guid.NewGuid(),
                        IssueId = issueMention.Id,
                        IssueNumber = 1,
                        IssueDisplayId = "ISSUE-001",
                        IssueTitle = issueMention.Title,
                        CurrentStatus = IssueStatus.Open,
                        CurrentPriority = IssuePriority.High,
                        Kind = TeamActivityKind.CommentAdded,
                        Actor = "Wichai",
                        CommentBody = "Please check clearance @MEP urgently",
                        OccurredAtUtc = DateTime.UtcNow.AddMinutes(-2)
                    },
                    new TeamActivityItem
                    {
                        ActivityId = Guid.NewGuid(),
                        IssueId = issueOther.Id,
                        IssueNumber = 2,
                        IssueDisplayId = "ISSUE-002",
                        IssueTitle = issueOther.Title,
                        CurrentStatus = IssueStatus.Open,
                        CurrentPriority = IssuePriority.Normal,
                        Kind = TeamActivityKind.Created,
                        Actor = "Wichai",
                        OccurredAtUtc = DateTime.UtcNow.AddMinutes(-5)
                    }
                };

                Exception threadError = null;
                var sta = new System.Threading.Thread(() =>
                {
                    try
                    {
                        var readStore = new ActivityReadStateStore(Path.Combine(scope.Root, "readstate-ch.json"));
                        using var pop = new ActivityNotificationPopoverControl();
                        pop.CreateControl();
                        pop.Bind(activities, new[] { issueMention, issueOther }, readStore, new[] { "Somchai K." }, teamSyncFolder: channelA);
                        Equal(1, pop.MentionCardCount);

                        using var form = new TeamActivityForm(
                            activities,
                            new[] { issueMention, issueOther },
                            readStore,
                            new[] { "Somchai K." },
                            _ => null,
                            null,
                            null,
                            teamSyncFolder: channelA);
                        form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                        form.Location = new System.Drawing.Point(-2200, -2200);
                        form.Show();
                        Equal(2, form.VisibleCardCount);
                        Equal(1, form.MentionCardCount);
                        form.SelectMentionsFilterForTest();
                        Equal(1, form.VisibleCardCount);
                        Equal(issueMention.Id, form.SelectedIssueIdInFeed);
                        using var bmp = new System.Drawing.Bitmap(980, 620);
                        form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 980, 620));
                    }
                    catch (Exception ex)
                    {
                        threadError = ex;
                    }
                });
                sta.SetApartmentState(System.Threading.ApartmentState.STA);
                sta.Start();
                sta.Join();
                if (threadError != null) throw new Exception("Channel isolation & @Mentions activity STA test failed", threadError);
            }
            finally
            {
                BIMIssueManager.AddIn.Infrastructure.Templates.IssueTemplateService.CustomTemplatesFilePath = prevTemplatesPath;
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
            }
        }

        private static void TestMeetingPackRolloverAndLocalizationParity()
        {
            var profile = new MeetingPackProfile
            {
                MeetingNumber = "BIM-MTG-04",
                ReviewCycle = "Cycle 1 Clash Review",
                MeetingDate = "2026-12-03",
                MeetingTimeRange = "09:30 - 11:30",
                Location = "Old Room",
                NextMeetingDate = "2026-12-10",
                NextMeetingTime = "14:00 - 16:00",
                NextMeetingLocation = "Main Boardroom"
            };

            var undo = MeetingPackRolloverHelper.CaptureUndoState(profile);
            MeetingPackRolloverHelper.AdvanceToNextMeeting(profile, totalIssues: 20, closedIssues: 12, unclosedIssues: 8, overdueIssues: 2, totalClashes: 50, remainingClashes: 18);

            Equal("BIM-MTG-05", profile.MeetingNumber);
            Equal("Cycle 2 Clash Review", profile.ReviewCycle);
            Equal("2026-12-10", profile.MeetingDate);
            Equal("14:00 - 16:00", profile.MeetingTimeRange);
            Equal("Main Boardroom", profile.Location);
            Equal("2026-12-17", profile.NextMeetingDate);
            True(profile.PreviousMeetingSnapshot != null, "Snapshot captured on rollover");
            Equal("BIM-MTG-04", profile.PreviousMeetingSnapshot.MeetingNumber);
            Equal(12, profile.PreviousMeetingSnapshot.ClosedIssues);

            MeetingPackRolloverHelper.RestoreUndoState(profile, undo);
            Equal("BIM-MTG-04", profile.MeetingNumber);
            Equal("Cycle 1 Clash Review", profile.ReviewCycle);
            Equal("2026-12-03", profile.MeetingDate);
            True(profile.PreviousMeetingSnapshot == null, "Undo restores null previous snapshot");

            // Check EN/TH key parity for all new MeetingPack & Tip.MeetingPack keys
            var enKeys = BIMIssueManager.AddIn.Presentation.Localization.StringsEn.All.Keys
                .Where(k => k.StartsWith("MeetingPack.", StringComparison.Ordinal) || k.StartsWith("Tip.MeetingPack.", StringComparison.Ordinal))
                .ToList();
            True(enKeys.Count >= 40, "All MeetingPack v3.5.0.0 localization & tooltip keys registered");
            foreach (var key in enKeys)
            {
                True(BIMIssueManager.AddIn.Presentation.Localization.StringsTh.All.ContainsKey(key), "TH key present for " + key);
                True(!string.IsNullOrWhiteSpace(BIMIssueManager.AddIn.Presentation.Localization.StringsEn.All[key]), "EN non-empty for " + key);
                True(!string.IsNullOrWhiteSpace(BIMIssueManager.AddIn.Presentation.Localization.StringsTh.All[key]), "TH non-empty for " + key);
            }
        }

        private static void TestMeetingPackOverhaulEndToEnd(Scope scope)
        {
            var prevSettingsPath = AppSettingsService.CustomSettingsFilePath;
            var saved = Loc.GetCurrentSettings();
            try
            {
                AppSettingsService.CustomSettingsFilePath = Path.Combine(scope.Root, "mp-v35-settings.xml");
                Loc.ApplySettings(new AppSettings { Language = AppLanguage.English }, persist: false);
                TeamDirectoryService.SaveFullDirectoryFromNavisworks(
                    new TeamDirectoryDocument
                    {
                        Members =
                        {
                            new TeamMemberEntry { DisplayName = "Somchai MEP", Email = "somchai@mp.test", Role = "MEP Engineer", Department = "MEP Systems", DisciplineCode = "MEP" },
                            new TeamMemberEntry { DisplayName = "Nattapong ST", Email = "nattapong@mp.test", Role = "Structural Engineer", Department = "Structural", DisciplineCode = "ST" }
                        }
                    },
                    updatedByOverride: "TestAdmin");

                // Secondary building database with Watchers and 2 images (Before & After)
                var bld2Dir = Path.Combine(scope.Root, "Bldg2");
                Directory.CreateDirectory(bld2Dir);
                var bld2Model = Path.Combine(bld2Dir, "Tower_B15.nwf");
                File.WriteAllText(bld2Model, "stub");
                using var db2 = new IssueDatabase(bld2Model, DatabaseStorageMode.SharedSiblingFolder, null, false);
                var imgSvc2 = new IssueImageService(db2);
                var mepOpen = new Issue(
                    "Chilled water clash",
                    "",
                    IssueStatus.Open,
                    IssuePriority.Critical,
                    assignee: "Somchai MEP",
                    dueDate: DateTime.Today.AddDays(-2),
                    isPublished: true,
                    watchers: new[] { "[MEP]", "[ST]" });
                db2.Add(mepOpen);
                using (var bmp1 = new System.Drawing.Bitmap(40, 30)) imgSvc2.AddSnapshot(mepOpen.Id, bmp1);
                using (var bmp2 = new System.Drawing.Bitmap(40, 30)) imgSvc2.AddSnapshot(mepOpen.Id, bmp2);

                var stClosed = new Issue(
                    "Beam sleeve fixed",
                    "",
                    IssueStatus.Closed,
                    IssuePriority.Normal,
                    assignee: "Nattapong ST",
                    dueDate: DateTime.Today.AddDays(-1),
                    isPublished: true);
                db2.Add(stClosed);

                // Active building DB also gets an issue for Grid Filter test
                var activeOpen = new Issue("Active corridor clearance", "", IssueStatus.InProgress, IssuePriority.High, assignee: "Somchai MEP", isPublished: true);
                scope.Database.Add(activeOpen);

                var profile = new MeetingPackProfile
                {
                    ProjectName = "TestTower",
                    MeetingNumber = "BIM-MTG-04",
                    IssueScope = MeetingPackIssueScope.AllPublished,
                    IncludePriorityAndWatchers = true,
                    IncludeBeforeAfterPhotos = true,
                    EnableAutoFilter = true,
                    EnablePrintReadySetup = true,
                    EmbedWeeklyKpiChart = true,
                    IncludeWowDelta = true,
                    PreviousMeetingSnapshot = new MeetingPackSnapshot
                    {
                        MeetingNumber = "BIM-MTG-03",
                        MeetingDate = "2026-11-26",
                        TotalIssues = 5,
                        ClosedIssues = 0,
                        UnclosedIssues = 5,
                        OverdueIssues = 3,
                        TotalClashes = 20,
                        RemainingClashes = 20
                    },
                    Buildings =
                    {
                        new MeetingBuildingSource { BuildingCode = "B14", IsActiveDocument = true, DatabasePath = scope.Database.DatabasePath, Included = true },
                        new MeetingBuildingSource { BuildingCode = "B15", IsActiveDocument = false, ModelFilePath = bld2Model, DatabasePath = db2.DatabasePath, Included = true }
                    }
                };

                var dsAll = MeetingPackDataBuilder.BuildDataset(profile, scope.Database, null);
                Equal(3, dsAll.TotalIssues);
                True(dsAll.Buildings[1].AfterImageRelativePaths.ContainsKey(mepOpen.Id), "Secondary read-only DB loads After image path");
                True(dsAll.Buildings[1].Issues[0].Watchers.Contains("[MEP]"), "Secondary read-only DB loads IssueWatchers");
                True(dsAll.Delta != null && dsAll.Delta.HasBaseline, "WoW Delta baseline calculated");
                Equal(1, dsAll.Delta.ClosedDelta);

                // Scope filtering: ActiveOnly vs CurrentGridFilter
                profile.IssueScope = MeetingPackIssueScope.ActiveOnly;
                var dsActive = MeetingPackDataBuilder.BuildDataset(profile, scope.Database, null);
                Equal(2, dsActive.TotalIssues);

                profile.IssueScope = MeetingPackIssueScope.CurrentGridFilter;
                var dsGrid = MeetingPackDataBuilder.BuildDataset(profile, scope.Database, null, new HashSet<Guid> { activeOpen.Id });
                Equal(3, dsGrid.TotalIssues);
                var dsGridExcluded = MeetingPackDataBuilder.BuildDataset(profile, scope.Database, null, new HashSet<Guid>());
                Equal(2, dsGridExcluded.TotalIssues);

                // Reset to AllPublished and export full 6-sheet workbook (PlaceInCell + Native Chart + AutoFilter + PrintReady + Before/After)
                profile.IssueScope = MeetingPackIssueScope.AllPublished;
                var masterXlsx = Path.Combine(scope.Root, "Master_Pack.xlsx");
                var exporter = new MeetingPackExcelService();
                exporter.ExportWorkbook(dsAll, masterXlsx, ExcelImageExportMode.PlaceInCell);

                using (var zip = ZipFile.OpenRead(masterXlsx))
                {
                    var contentTypes = new StreamReader(zip.GetEntry("[Content_Types].xml").Open()).ReadToEnd();
                    True(contentTypes.Contains("chart1.xml"), "Content_Types registers Native KPI chart");
                    True(zip.GetEntry("xl/charts/chart1.xml") != null, "Native Excel chart1.xml emitted alongside PlaceInCell richData");

                    var wbXml = new StreamReader(zip.GetEntry("xl/workbook.xml").Open()).ReadToEnd();
                    True(wbXml.Contains("_xlnm.Print_Titles"), "Print_Titles definedNames emitted when Print-Ready enabled");

                    var s2Xml = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml").Open()).ReadToEnd();
                    True(s2Xml.Contains("Week-over-Week KPI Delta"), "Sheet 2 contains Delta table");

                    var s3Xml = new StreamReader(zip.GetEntry("xl/worksheets/sheet3.xml").Open()).ReadToEnd();
                    True(s3Xml.Contains("<autoFilter ref=\"A4:"), "Sheet 3 Issue Log emits AutoFilter");
                    True(s3Xml.Contains("<headerFooter>"), "Sheet 3 emits Print-Ready headerFooter");
                    True(s3Xml.Contains("Page &amp;P of &amp;N"), "Sheet 3 footer includes Page X of Y");
                    True(s3Xml.Contains("Before Image") && s3Xml.Contains("After Image"), "Sheet 3 includes Before / After columns");
                    True(s3Xml.Contains("Priority") && s3Xml.Contains("Watchers"), "Sheet 3 includes Priority & Watchers columns");
                    True(s3Xml.Contains("[MEP], [ST]"), "Sheet 3 exports normalized Watchers from secondary DB");

                    var s6Xml = new StreamReader(zip.GetEntry("xl/worksheets/sheet6.xml").Open()).ReadToEnd();
                    True(s6Xml.Contains("<drawing r:id=\"rIdDraw1\"/>"), "Sheet 6 binds native chart drawing even when PlaceInCell is active");
                }

                // Partial sheet selection (2 of 6 sheets) + FloatingInCell mode
                profile.IncludeSheetAgenda = false;
                profile.IncludeSheetMinutes = false;
                profile.IncludeSheetIssueLog = true;
                profile.IncludeSheetClashDetection = false;
                profile.IncludeSheetRolesDirectory = false;
                profile.IncludeSheetWeeklyKpi = true;
                var partialXlsx = Path.Combine(scope.Root, "Partial_Floating.xlsx");
                var dsPartial = MeetingPackDataBuilder.BuildDataset(profile, scope.Database, null);
                exporter.ExportWorkbook(dsPartial, partialXlsx, ExcelImageExportMode.FloatingInCell);
                using (var zip = ZipFile.OpenRead(partialXlsx))
                {
                    True(zip.GetEntry("xl/worksheets/sheet2.xml") != null && zip.GetEntry("xl/worksheets/sheet3.xml") == null, "Partial export writes exact 2 selected sheets");
                    True(zip.GetEntry("xl/drawings/drawing1.xml") != null && zip.GetEntry("xl/charts/chart1.xml") != null, "Floating images + chart co-exist across partial sheets");
                }

                // Bundle export: Split by Role / Department + Action Digest
                profile.IncludeSheetAgenda = true;
                profile.IncludeSheetMinutes = true;
                profile.IncludeSheetClashDetection = true;
                profile.IncludeSheetRolesDirectory = true;
                var digest = MeetingPackDataBuilder.BuildActionDigestText(dsAll, TeamDirectoryService.Load()?.Members);
                True(digest.Contains("BIM-MTG-04") && digest.Contains("MEP"), "Meeting Pack Action Digest formats meeting header and discipline groups");

                var splitPaths = exporter.ExportSplitWorkbooksByDepartment(dsAll, masterXlsx, ExcelImageExportMode.PlaceInCell);
                Equal(2, splitPaths.Count);
                True(splitPaths.Any(p => p.EndsWith("_MEP.xlsx", StringComparison.OrdinalIgnoreCase)), "Split export generates _MEP.xlsx");
                True(splitPaths.Any(p => p.EndsWith("_ST.xlsx", StringComparison.OrdinalIgnoreCase)), "Split export generates _ST.xlsx");
                Equal(0, Directory.GetFiles(scope.Root, "*.tmp").Length);
            }
            finally
            {
                AppSettingsService.CustomSettingsFilePath = prevSettingsPath;
                Loc.ApplySettings(saved, persist: false);
            }
        }

        private static void TestImageRoleAutoTagExplicitPinAndSyncRoundTrip(Scope scope)
        {
            // 1. Legacy v20 DB migration -> v21 backfills earliest=Before and latest=After, passes Backup validation
            var v20Path = CreateFixture(scope, 20);
            var historicIssueGuid = Guid.Parse(IssueId);
            var historicImageGuid = Guid.Parse(ImageId);
            var laterImageId = Guid.NewGuid();
            Execute(v20Path, "UPDATE IssueImages SET DisplayOrder = 1 WHERE IssueId = '" + IssueId + "';"
                + "INSERT INTO IssueImages (Id, IssueId, RelativePath, CreatedAtUtc, DisplayOrder) VALUES ('"
                + laterImageId + "','" + IssueId + "','images/" + IssueId + "/" + laterImageId + ".png','2026-03-01T00:00:00.0000000Z',0);");
            scope.Database.Dispose();
            File.Copy(v20Path, scope.Database.DatabasePath, true);
            using var upgraded = scope.OpenDatabase();
            AssertCurrent(upgraded.DatabasePath);

            var imgSvc = new IssueImageService(upgraded);
            var migratedImgs = upgraded.GetIssueImages(historicIssueGuid);
            Equal(2, migratedImgs.Count);
            foreach (var mi in migratedImgs)
            {
                var p = imgSvc.GetImagePath(mi);
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                using var bmp = new System.Drawing.Bitmap(12, 12);
                bmp.Save(p, System.Drawing.Imaging.ImageFormat.Png);
            }
            var fixtureAttPath = Path.Combine(upgraded.ImageStorageDirectory, AttachmentRelativePath());
            Directory.CreateDirectory(Path.GetDirectoryName(fixtureAttPath));
            File.WriteAllText(fixtureAttPath, "fixture attachment");
            var migOldest = migratedImgs.Single(x => x.Id == historicImageGuid);
            var migLatest = migratedImgs.Single(x => x.Id == laterImageId);
            Equal(IssueImageRole.Before, migOldest.ImageRole);
            Equal(IssueImageRole.After, migLatest.ImageRole);

            var backupPath = Path.Combine(scope.Root, "v21-role-backup.bimbackup");
            var backupSvc = new IssueBackupService(upgraded, scope.ModelKey);
            backupSvc.CreateBackup(backupPath);
            backupSvc.RestoreBackup(backupPath);
            Equal(IssueImageRole.Before, upgraded.GetIssueImages(historicIssueGuid).Single(x => x.Id == historicImageGuid).ImageRole);

            // 2. Auto-tag (1st=Before, subsequent=After) + Explicit Pin + History logging
            var issue = new Issue("Pipe Duct Clash", "Needs reroute", IssueStatus.Open, IssuePriority.High, assignee: "MEP", isPublished: true);
            upgraded.Add(issue);

            IssueImage img1, img2, img3;
            using (var b1 = new System.Drawing.Bitmap(24, 24))
            using (var g1 = System.Drawing.Graphics.FromImage(b1))
            {
                g1.Clear(System.Drawing.Color.Red);
                img1 = imgSvc.AddSnapshot(issue.Id, b1);
            }
            Equal(IssueImageRole.Before, img1.ImageRole);

            System.Threading.Thread.Sleep(25);
            using (var b2 = new System.Drawing.Bitmap(24, 24))
            using (var g2 = System.Drawing.Graphics.FromImage(b2))
            {
                g2.Clear(System.Drawing.Color.Green);
                img2 = imgSvc.AddSnapshot(issue.Id, b2);
            }
            var afterTwo = upgraded.GetIssueImages(issue.Id);
            Equal(IssueImageRole.Before, afterTwo.Single(x => x.Id == img1.Id).ImageRole);
            Equal(IssueImageRole.After, afterTwo.Single(x => x.Id == img2.Id).ImageRole);

            System.Threading.Thread.Sleep(25);
            using (var b3 = new System.Drawing.Bitmap(24, 24))
            using (var g3 = System.Drawing.Graphics.FromImage(b3))
            {
                g3.Clear(System.Drawing.Color.Blue);
                img3 = imgSvc.AddSnapshot(issue.Id, b3);
            }
            var afterThree = upgraded.GetIssueImages(issue.Id);
            Equal(IssueImageRole.Before, afterThree.Single(x => x.Id == img1.Id).ImageRole);
            Equal(IssueImageRole.None, afterThree.Single(x => x.Id == img2.Id).ImageRole);
            Equal(IssueImageRole.After, afterThree.Single(x => x.Id == img3.Id).ImageRole);

            // Pin img2 explicitly as After (overriding newer sketch img3)
            True(imgSvc.SetImageRole(issue.Id, img2.Id, IssueImageRole.After), "SetImageRole succeeds");
            var pinned = upgraded.GetIssueImages(issue.Id);
            Equal(IssueImageRole.Before, pinned.Single(x => x.Id == img1.Id).ImageRole);
            Equal(IssueImageRole.After, pinned.Single(x => x.Id == img2.Id).ImageRole);
            Equal(IssueImageRole.None, pinned.Single(x => x.Id == img3.Id).ImageRole);
            Equal(1L, Convert.ToInt64(Scalar(upgraded.DatabasePath, "SELECT COUNT(*) FROM IssueHistoryChanges WHERE FieldName='ImageRole'")));

            IssueImage resolvedBefore, resolvedAfter;
            IssueImageRoleHelper.ResolveBeforeAfter(pinned, out resolvedBefore, out resolvedAfter);
            Equal(img1.Id, resolvedBefore.Id);
            Equal(img2.Id, resolvedAfter.Id);

            // 3. Report & Meeting Pack (Active + Read-Only Secondary DB) honor explicit Before/After pin
            var reportData = IssueReportDataBuilder.Build(upgraded, imgSvc, null, null, new[] { issue }, includeDrafts: true);
            Equal(1, reportData.Items.Count);
            True(File.ReadAllBytes(imgSvc.GetImagePath(img1)).SequenceEqual(reportData.Items[0].PrimaryImageBytes), "Report uses Before bytes");
            True(File.ReadAllBytes(imgSvc.GetImagePath(img2)).SequenceEqual(reportData.Items[0].SecondaryImageBytes), "Report uses explicitly pinned After bytes");

            var activeDs = MeetingPackDataBuilder.LoadBuildingDataset(new MeetingBuildingSource { IsActiveDocument = true }, upgraded, null, includeDrafts: true);
            Equal(img1.RelativePath, activeDs.PrimaryImageRelativePaths[issue.Id]);
            Equal(img2.RelativePath, activeDs.AfterImageRelativePaths[issue.Id]);

            var secondaryDs = MeetingPackDataBuilder.LoadBuildingDataset(new MeetingBuildingSource { IsActiveDocument = false, DatabasePath = upgraded.DatabasePath }, null, null, includeDrafts: true);
            Equal(img1.RelativePath, secondaryDs.PrimaryImageRelativePaths[issue.Id]);
            Equal(img2.RelativePath, secondaryDs.AfterImageRelativePaths[issue.Id]);

            // 4. .bimsync Role Sync + Legacy Pre-v21 Backward Compatibility
            var channelId = Guid.NewGuid();
            var syncA = new IssueSyncService(upgraded, imgSvc, new BIMIssueManager.AddIn.Infrastructure.Attachments.IssueAttachmentService(upgraded));
            var pkgPath = Path.Combine(scope.Root, "role-sync.bimsync");
            syncA.ExportPackage(pkgPath, SyncExportScope.AllPublished, new[] { issue }, null, true, false, false, "ModelA", scope.ModelKey, channelId: channelId);

            using (var zip = ZipFile.OpenRead(pkgPath))
            {
                var xmlText = new StreamReader(zip.GetEntry("sync-manifest.xml").Open()).ReadToEnd();
                True(xmlText.Contains("role=\"Before\"") && xmlText.Contains("role=\"After\""), ".bimsync manifest emits role attributes");
            }

            var peerDir = Path.Combine(scope.Root, "PeerV21");
            Directory.CreateDirectory(peerDir);
            var peerModel = Path.Combine(peerDir, "peer.nwf");
            File.WriteAllText(peerModel, "stub");
            using var peerDb = new IssueDatabase(peerModel, DatabaseStorageMode.SharedSiblingFolder, null, false);
            var peerImgSvc = new IssueImageService(peerDb);
            var syncB = new IssueSyncService(peerDb, peerImgSvc, new BIMIssueManager.AddIn.Infrastructure.Attachments.IssueAttachmentService(peerDb));
            var analysis = syncB.AnalyzePackage(pkgPath, peerModel, "ModelA", expectedChannelId: channelId);
            try
            {
                Equal(3, analysis.Items[0].IncomingRecord.Images.Count);
                Equal("After", analysis.Items[0].IncomingRecord.Images.Single(x => x.Id == img2.Id).ImageRole);
                syncB.ApplyMerge(analysis);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(analysis);
            }

            var peerImgs = peerDb.GetIssueImages(issue.Id);
            Equal(IssueImageRole.Before, peerImgs.Single(x => x.Id == img1.Id).ImageRole);
            Equal(IssueImageRole.After, peerImgs.Single(x => x.Id == img2.Id).ImageRole);
            Equal(IssueImageRole.None, peerImgs.Single(x => x.Id == img3.Id).ImageRole);

            // Simulate peer repinning img3 as After, then receiving legacy pre-v21 .bimsync without role attribute -> existing roles preserved
            True(peerImgSvc.SetImageRole(issue.Id, img3.Id, IssueImageRole.After), "Peer switches After to img3");

            var legacyPkgPath = Path.Combine(scope.Root, "legacy-no-role.bimsync");
            File.Copy(pkgPath, legacyPkgPath, true);
            using (var zip = ZipFile.Open(legacyPkgPath, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("sync-manifest.xml");
                System.Xml.Linq.XDocument xdoc;
                using (var s = entry.Open()) xdoc = System.Xml.Linq.XDocument.Load(s);
                xdoc.Root.Element("PackageId").Value = Guid.NewGuid().ToString("D");
                foreach (var imgEl in xdoc.Descendants("Image"))
                {
                    imgEl.Attribute("role")?.Remove();
                }
                foreach (var issueEl in xdoc.Descendants("Issue"))
                {
                    issueEl.Element("Title").Value = "Pipe Duct Clash Legacy Update";
                    issueEl.Element("UpdatedAtUtc").Value = DateTime.UtcNow.AddMinutes(5).ToString("o", System.Globalization.CultureInfo.InvariantCulture);
                }
                entry.Delete();
                var replaced = zip.CreateEntry("sync-manifest.xml");
                using var outStream = replaced.Open();
                xdoc.Save(outStream);
            }

            var legacyAnalysis = syncB.AnalyzePackage(legacyPkgPath, peerModel, "ModelA", expectedChannelId: channelId);
            try
            {
                True(legacyAnalysis.Items[0].IncomingRecord.Images.All(x => x.ImageRole == null), "Pre-v21 .bimsync parses ImageRole as null");
                syncB.ApplyMerge(legacyAnalysis);
            }
            finally
            {
                IssueSyncService.CleanupAnalysis(legacyAnalysis);
            }

            var afterLegacyPeer = peerDb.GetIssueImages(issue.Id);
            Equal(IssueImageRole.Before, afterLegacyPeer.Single(x => x.Id == img1.Id).ImageRole);
            Equal(IssueImageRole.After, afterLegacyPeer.Single(x => x.Id == img3.Id).ImageRole);

            // 5. EN/TH Localization & Tooltip key parity for v3.6.0.0
            var expectedKeys = new[]
            {
                "Images.RoleBefore", "Images.RoleAfter", "Images.RoleRef",
                "Images.SetBefore", "Images.SetAfter", "Images.ClearRole",
                "Images.CaptureAfter", "Images.AddFile", "Images.AddAfterFile",
                "Images.SavedBeforeToast", "Images.SavedAfterToast", "Images.RoleUpdatedToast",
                "Images.StatusPairReady", "Images.StatusBeforeOnly", "Images.StatusEmpty",
                "Revit.Capture3DAfterButton", "Revit.AttachPhotoAfterButton",
                "Revit.ImagesAttachAfterPhoto", "Revit.ActionSnapshotsReady",
                "Tip.Images.CaptureAfter", "Tip.Images.AddFile",
                "Tip.Images.SetBefore", "Tip.Images.SetAfter"
            };
            foreach (var key in expectedKeys)
            {
                True(BIMIssueManager.AddIn.Presentation.Localization.StringsEn.All.ContainsKey(key)
                    && !string.IsNullOrWhiteSpace(BIMIssueManager.AddIn.Presentation.Localization.StringsEn.All[key]),
                    "EN key valid: " + key);
                True(BIMIssueManager.AddIn.Presentation.Localization.StringsTh.All.ContainsKey(key)
                    && !string.IsNullOrWhiteSpace(BIMIssueManager.AddIn.Presentation.Localization.StringsTh.All[key]),
                    "TH key valid: " + key);
            }
        }

        private static void TestActivityTimelineRedesignOptionAB(Scope scope)
        {
            // 1. SQLite GetRecentTeamActivity populates single-field FieldChangePreviousValue / NewValue
            var issue = new Issue("Timeline Diff Test", "Check diff badge", IssueStatus.Open, IssuePriority.Normal, assignee: "", isPublished: true);
            scope.Database.Add(issue);
            var persisted = scope.Database.GetAll().Single(i => i.Id == issue.Id);
            persisted.Update(
                persisted.Title,
                persisted.Description,
                persisted.Status,
                persisted.Priority,
                "Somchai K.",
                persisted.DueDate,
                persisted.Level,
                persisted.Location,
                persisted.RootCause);
            scope.Database.Update(persisted);

            var recent = scope.Database.GetRecentTeamActivity(20);
            var assigneeStep = recent.FirstOrDefault(e => e.IssueId == issue.Id
                && e.Kind == TeamActivityKind.Updated
                && string.Equals(e.ChangedFieldsSummary, "Assignee", StringComparison.Ordinal));
            True(assigneeStep != null, "Single-field Assignee history entry emitted");
            Equal(string.Empty, assigneeStep.FieldChangePreviousValue);
            Equal("Somchai K.", assigneeStep.FieldChangeNewValue);

            // 2. STA UI verification of Option A+B ActivityTimelinePanel (burst collapse, filters, diff painting)
            var now = DateTime.UtcNow;
            var syntheticEvents = new List<TeamActivityItem>
            {
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.CommentAdded,
                    Actor = "Thanakorn Boonlar",
                    CommentBody = "@Somchai K. please check beam elevation",
                    OccurredAtUtc = now.AddMinutes(-1)
                },
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.StatusChanged,
                    Actor = "Thanakorn Boonlar",
                    PreviousStatus = "Open",
                    NewStatus = "InReview",
                    OccurredAtUtc = now.AddMinutes(-5)
                },
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.Updated,
                    Actor = "Thanakorn Boonlar",
                    ChangedFieldsSummary = "Viewpoint",
                    OccurredAtUtc = now.AddMinutes(-10)
                },
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.Updated,
                    Actor = "Thanakorn Boonlar",
                    ChangedFieldsSummary = "Viewpoint",
                    OccurredAtUtc = now.AddMinutes(-11)
                },
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.Updated,
                    Actor = "Thanakorn Boonlar",
                    ChangedFieldsSummary = "Assignee",
                    FieldChangePreviousValue = "",
                    FieldChangeNewValue = "Somchai K.",
                    OccurredAtUtc = now.AddDays(-2)
                },
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.Updated,
                    Actor = "Thanakorn Boonlar",
                    ChangedFieldsSummary = "Images",
                    OccurredAtUtc = now.AddDays(-2).AddSeconds(-2)
                },
                new TeamActivityItem
                {
                    ActivityId = Guid.NewGuid(),
                    IssueId = issue.Id,
                    IssueNumber = 1,
                    IssueDisplayId = "ISSUE-001",
                    IssueTitle = issue.Title,
                    CurrentStatus = IssueStatus.InReview,
                    CurrentPriority = IssuePriority.High,
                    Kind = TeamActivityKind.Created,
                    Actor = "Thanakorn Boonlar",
                    OccurredAtUtc = now.AddDays(-2).AddSeconds(-3)
                }
            };

            Exception staError = null;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    var store = new ActivityReadStateStore(Path.Combine(scope.Root, "tl-read.json"));
                    using var form = new TeamActivityForm(
                        syntheticEvents,
                        new[] { persisted },
                        store,
                        new[] { "Somchai K." },
                        _ => null,
                        initialSelectedIssueId: issue.Id);
                    form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                    form.Location = new System.Drawing.Point(-2200, -2200);
                    form.Show();
                    True(form.PreviewTimelineBoxHeight >= 56, "Owner-drawn timeline measures readable height");
                    Equal(5, form.TimelineRenderedEntryCount);

                    form.SetTimelineCollapseForTest(false);
                    Equal(7, form.TimelineRenderedEntryCount);

                    form.SetTimelineFilterForTest(1); // Comments
                    Equal(1, form.TimelineRenderedEntryCount);

                    form.SetTimelineFilterForTest(2); // Changes
                    Equal(6, form.TimelineRenderedEntryCount);

                    form.SetTimelineCollapseForTest(true);
                    form.SetTimelineFilterForTest(0); // Back to All + Compact
                    Equal(5, form.TimelineRenderedEntryCount);

                    using var bmp = new System.Drawing.Bitmap(980, 680);
                    form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, 980, 680));
                }
                catch (Exception ex)
                {
                    staError = ex;
                }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA);
            sta.Start();
            sta.Join();
            if (staError != null) throw new Exception("Option A+B Timeline STA test failed", staError);

            // 3. EN/TH Localization & Tooltip key parity
            var keys = new[]
            {
                "Activity.TimelineFilterAll", "Activity.TimelineFilterComments", "Activity.TimelineFilterChanges",
                "Activity.TimelineCollapseNoise", "Activity.TimelineCatComment", "Activity.TimelineCatStatus",
                "Activity.TimelineCatMedia", "Activity.TimelineCatUpdate", "Activity.TimelineCatCreated",
                "Activity.TimelineBurstFormat", "Activity.TimelineSetupCollapsed",
                "Activity.TimelineExpand", "Activity.TimelineHide", "Activity.TimelineLatestTag",
                "Activity.TimelineEmptyFiltered", "Tip.Activity.TimelineFilterAll",
                "Tip.Activity.TimelineFilterComments", "Tip.Activity.TimelineFilterChanges",
                "Tip.Activity.TimelineCollapseNoise"
            };
            foreach (var k in keys)
            {
                True(BIMIssueManager.AddIn.Presentation.Localization.StringsEn.All.ContainsKey(k)
                    && !string.IsNullOrWhiteSpace(BIMIssueManager.AddIn.Presentation.Localization.StringsEn.All[k]),
                    "EN key valid: " + k);
                True(BIMIssueManager.AddIn.Presentation.Localization.StringsTh.All.ContainsKey(k)
                    && !string.IsNullOrWhiteSpace(BIMIssueManager.AddIn.Presentation.Localization.StringsTh.All[k]),
                    "TH key valid: " + k);
            }
        }

        private static void AssertButtonUnclipped(System.Windows.Forms.Button btn, string label)
        {
            True(btn != null && btn.Parent != null && !btn.UseMnemonic, label + " exists with UseMnemonic=false");
            True(btn.Left >= 0 && btn.Right <= btn.Parent.ClientSize.Width,
                $"{label} horizontally fits parent: Left={btn.Left}, Right={btn.Right}, ParentW={btn.Parent.ClientSize.Width}");
            True(btn.Top >= 0 && btn.Bottom <= btn.Parent.ClientSize.Height,
                $"{label} vertically fits parent: Top={btn.Top}, Bottom={btn.Bottom}, ParentH={btn.Parent.ClientSize.Height}");
            var textWidth = System.Windows.Forms.TextRenderer.MeasureText(
                btn.Text,
                btn.Font,
                new System.Drawing.Size(int.MaxValue, int.MaxValue),
                System.Windows.Forms.TextFormatFlags.NoPrefix).Width;
            True(btn.ClientSize.Width >= textWidth,
                $"{label} text fits: TextW={textWidth}, ClientW={btn.ClientSize.Width}");
        }

        private static void RunPure(string name, Action test) => RunCase(Suite.Pure, name, test);
        private static void RunSqlite(string name, Action<Scope> test) => RunScoped(Suite.SQLite, name, test);
        private static void RunFiles(string name, Action<Scope> test) => RunScoped(Suite.Files, name, test);
        private static void RunProcess(string name, Action<Scope> test) => RunScoped(Suite.Process, name, test);

        private static void RunScoped(Suite suite, string name, Action<Scope> test) =>
            RunCase(suite, name, () => { using var scope = new Scope(); test(scope); });

        private static void RunCase(Suite suite, string name, Action test)
        {
            if (_selectedSuite.HasValue && suite != _selectedSuite) return;
            try
            {
                var run = System.Threading.Tasks.Task.Run(test);
                if (!((IAsyncResult)run).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(75)))
                {
                    Console.Error.WriteLine("TIMEOUT " + name);
                    Environment.Exit(2);
                }
                run.GetAwaiter().GetResult();
                _passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception error)
            {
                _failed++;
                Console.WriteLine("FAIL " + name + ": " + error);
            }
        }

    }
}
