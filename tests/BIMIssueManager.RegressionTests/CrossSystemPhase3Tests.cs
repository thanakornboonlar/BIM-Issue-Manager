using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Xml;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.RegressionTests
{
    internal static partial class Program
    {
        private static void RunCrossSystemPhase3Tests()
        {
            RunPure("R8 permanent package failures are separate from auth, throttling and network errors", () =>
            {
                foreach (var status in new[] { 400, 404, 410, 422 })
                    True(CloudSyncQuarantinePolicy.IsPermanentPackageError(new CloudPackageHttpException(status, "")), "HTTP " + status);
                foreach (var status in new[] { 401, 403, 429, 500, 503, 599 })
                    True(!CloudSyncQuarantinePolicy.IsPermanentPackageError(new CloudPackageHttpException(status, "")), "HTTP " + status);
                foreach (var error in new Exception[] { new InvalidDataException(), new XmlException(), new FormatException() })
                    True(CloudSyncQuarantinePolicy.IsPermanentPackageError(error), error.GetType().Name);
                foreach (var error in new Exception[] { new TimeoutException(), new HttpRequestException(), new IOException(), new InvalidOperationException() })
                    True(!CloudSyncQuarantinePolicy.IsPermanentPackageError(error), error.GetType().Name);
            });

            RunPure("R8 a failed package sharing a timestamp remains eligible for retry", () =>
            {
                var created = new DateTime(2026, 12, 6, 2, 0, 0, DateTimeKind.Utc);
                var tracker = new CloudPullWatermarkTracker(created.AddMinutes(-1));
                tracker.RecordSuccess(created);
                tracker.RecordFailure("temporarily unavailable", "HTTP 503", created);
                tracker.RecordSuccess(created.AddMinutes(1));
                Equal(created.AddMilliseconds(-1), tracker.CurrentWatermarkUtc);
                True(tracker.HasFailure, "The exclusive pull cursor must not skip the failed peer");
            });

            RunFiles("R8 three strikes persist quarantine, unblock the next package and rewind on retry", scope =>
            {
                var now = new DateTime(2026, 12, 6, 2, 0, 0, DateTimeKind.Utc);
                var bad = now.AddMinutes(1);
                var good = now.AddMinutes(2);
                var file = Path.Combine(scope.Root, "quarantine.json");
                var storeId = Guid.NewGuid();
                var store = new CloudSyncQuarantineStore(file, storeId);
                const string poison = "corrupt-package";
                var transient = new Exception[] { new CloudPackageHttpException(503, ""), new CloudPackageHttpException(401, ""), new TimeoutException() };
                for (var attempt = 0; attempt < 6; attempt++)
                {
                    var error = transient[attempt % transient.Length];
                    var tracker = new CloudPullWatermarkTracker(now);
                    if (CloudSyncQuarantinePolicy.IsPermanentPackageError(error))
                        store.RecordPermanentFailure("transient", bad, error.Message, now.AddSeconds(attempt));
                    tracker.RecordFailure("transient", error.Message, bad);
                    tracker.RecordSuccess(good);
                    Equal(now, tracker.CurrentWatermarkUtc);
                }
                True(!File.Exists(file), "Transient errors never increment strikes");

                for (var strike = 1; strike <= 3; strike++)
                {
                    var tracker = new CloudPullWatermarkTracker(now);
                    var entry = store.RecordPermanentFailure(poison, bad, "Invalid ZIP", now.AddSeconds(strike));
                    Equal(strike, entry.FailureCount);
                    if (entry.IsQuarantined) tracker.RecordQuarantinedSkip(bad);
                    else tracker.RecordFailure(poison, "Invalid ZIP", bad);
                    tracker.RecordSuccess(good);
                    Equal(strike == 3 ? good : now, tracker.CurrentWatermarkUtc);
                }

                var reopened = new CloudSyncQuarantineStore(file, storeId);
                True(reopened.IsQuarantined(poison), "Quarantine survives restart");
                var entryInNewSession = reopened.Read().Single();
                Equal(bad, entryInNewSession.CreatedAtUtc);
                Equal(now.AddSeconds(1), entryInNewSession.FirstFailedAtUtc);
                Equal(now.AddSeconds(3), entryInNewSession.QuarantinedAtUtc);
                Equal("Invalid ZIP", entryInNewSession.LastError);
                var binding = Round3Cloud(false);
                binding.LastPullWatermarkUtc = good;
                DateTime? persistedWatermark = null;
                using var coordinator = new CloudSyncCoordinator(scope.Database, Sync(scope.Database), binding,
                    scope.ModelKey, "TestModel.nwf", updated => persistedWatermark = updated.LastPullWatermarkUtc,
                    enableBackgroundTimers: false, conflictRetentionRoot: scope.Root, quarantineStore: reopened);
                Equal(1, coordinator.CurrentSnapshot.QuarantinedPackageCount);

                var retried = false;
                coordinator.RetryQuarantinedPackages(() =>
                {
                    retried = true;
                    Equal(bad.AddMilliseconds(-1), coordinator.Binding.LastPullWatermarkUtc);
                    True(!new CloudSyncQuarantineStore(file, storeId).IsQuarantined(poison), "Retry clears persisted quarantine");
                    return new ChannelSyncRunResult();
                });
                True(retried, "Retry triggers another sync");
                Equal(bad.AddMilliseconds(-1), persistedWatermark);
                Equal(1, reopened.RecordPermanentFailure(poison, bad, "Still invalid", now.AddSeconds(4)).FailureCount);
            });

            RunPure("Cloud Sync progress localization keys exist in EN/TH without literal double ampersands", () =>
            {
                var saved = Loc.GetCurrentSettings().Clone();
                try
                {
                    var progressKeys = new[]
                    {
                        "CloudSync.SyncingButton",
                        "CloudSync.ConnectingStatus",
                        "CloudSync.SyncingStatus",
                        "CloudSync.CancellingStatus",
                        "CloudSync.CancelledStatus"
                    };
                    var singleAmpersandKeys = new[]
                    {
                        "CloudSync.AutoSyncCheck",
                        "CloudSync.NotConnected",
                        "Revit.CloudAutoSyncCheck",
                        "CloudPicker.ModeCloud",
                        "CloudPicker.RoleSuperAdmin",
                        "CloudPicker.RoleTeamAdmin",
                        "CloudPicker.RoleAssignee",
                        "CloudPicker.ConnectAndSyncButton",
                        "Tip.CloudPicker.ModeCloud"
                    };

                    foreach (var lang in new[] { AppLanguage.English, AppLanguage.Thai })
                    {
                        var next = saved.Clone();
                        next.Language = lang;
                        Loc.ApplySettings(next, persist: false);

                        foreach (var key in progressKeys)
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && val != key, $"Loc key '{key}' exists for {lang}");
                        }

                        foreach (var key in singleAmpersandKeys)
                        {
                            var val = Loc.Get(key);
                            True(!string.IsNullOrWhiteSpace(val) && val != key, $"Loc key '{key}' exists for {lang}");
                            True(!val.Contains("&&"), $"Loc key '{key}' in {lang} must not contain literal '&&'");
                        }
                    }
                }
                finally
                {
                    Loc.ApplySettings(saved, persist: false);
                }
            });

            RunFiles("Cancelled CloudSyncCoordinator.SyncNow throws OperationCanceledException without Offline/Error status", scope =>
            {
                var binding = Round3Cloud(true);
                using var coordinator = new CloudSyncCoordinator(scope.Database, Sync(scope.Database), binding,
                    scope.ModelKey, "TestModel.nwf", enableBackgroundTimers: false, conflictRetentionRoot: scope.Root);
                using var cts = new CancellationTokenSource();
                cts.Cancel();

                var threwCanceled = false;
                try
                {
                    coordinator.SyncNow(false, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    threwCanceled = true;
                }

                True(threwCanceled, "Pre-cancelled SyncNow should throw OperationCanceledException immediately");
                True(coordinator.CurrentSnapshot.Status != ChannelAutoSyncStatus.Offline
                    && coordinator.CurrentSnapshot.Status != ChannelAutoSyncStatus.Error,
                    "Cancelled SyncNow must not leave coordinator status Offline or Error");
                Equal(string.Empty, coordinator.CurrentSnapshot.LastError ?? string.Empty);
            });
        }
    }
}
