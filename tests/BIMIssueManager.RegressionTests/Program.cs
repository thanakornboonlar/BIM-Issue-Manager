using System;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Navisworks.Api.Clash;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Activity;
using BIMIssueManager.AddIn.Infrastructure.Backup;
using BIMIssueManager.AddIn.Infrastructure.Clash;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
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
                if (args.Length != 2 || args[0] != "--suite" ||
                    !Enum.GetNames(typeof(Suite)).Contains(args[1], StringComparer.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("Usage: BIMIssueManager.RegressionTests [--suite pure|sqlite|files|process]");
                    return 2;
                }
                _selectedSuite = (Suite)Enum.Parse(typeof(Suite), args[1], true);
            }
            RunBoundaryTests();
            RunIdentityTests();
            RunRecoveryTests();
            RunSharedStorageTests();
            RunOneDriveSyncTests();
            RunSpatialMetadataTests();
            RunSqlite("Fresh database initializes at v20", scope =>
                Equal(20L, Scalar(scope.Database.DatabasePath, "SELECT Version FROM SchemaInfo")));
            for (var version = 1; version <= 20; version++)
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
                "UPDATE SchemaInfo SET Version=21;", 21));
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
            RunPure("ActivityNotificationPopover renders Style B, filters Unread, jumps/opens details, and preselects TeamActivityForm", TestActivityNotificationPopoverStyleB);
            RunPure("Rich UiTheme ToolTip configures 1200ms delay, parses title/body/hint, and measures EN/TH tooltips cleanly", TestRichUiThemeToolTip);
            RunSqlite("ReportBuilderForm PreparedBy Pick button renders unclipped in EN and TH", TestReportBuilderPickButtonBounds);
            RunSqlite("IssueManagerControl Batch Action Bar keeps uniform 28px height and More overflow", TestBatchActionBarResponsiveOverflow);
            RunSqlite("Team activity feed queries creation, status, local comments, and synced comments", TestTeamActivityQueries);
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
            var equivalent = new[] { "01000", "00100", "00100", "00100", "00011" };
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
                    Equal(equivalent[i][c] == '0',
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

                        // Switch to Identity & Team tab (index 3)
                        form.MainTabControlForTest.SelectedIndex = 3;
                        System.Windows.Forms.Application.DoEvents();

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
