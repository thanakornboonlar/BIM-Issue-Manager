using System;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.Auth;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    /// <summary>
    /// R4: only ONE background auto-sync transport (Cloud Sync or OneDrive Channel) may run per
    /// SQLite database. Both coordinators hook <c>IssueDatabase.LocalDataMutated</c> and exchange
    /// overlapping <c>.bimsync</c> packages with different watermarks / channel ids, so running both
    /// risks ping-pong re-exports and conflicting merges. Shared by Navisworks and Revit.
    /// </summary>
    internal static class SyncTransportPolicy
    {
        internal static bool IsCloudBindingPullOnly(CloudSyncBinding binding)
        {
            if (binding == null || !binding.IsConfigured)
            {
                return false;
            }

            if (binding.IsReadOnlyPullOnly)
            {
                return true;
            }

            try
            {
                if (DesktopAuthService.TryGetActiveSessionForPortal(binding.ApiBaseUrl, out var session)
                    && session != null)
                {
                    var sessionRole = session.GetProjectRole(binding.ProjectId);
                    if (string.Equals(sessionRole, "Watcher", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        internal static bool ShouldShowLegacyOneDriveUi(AppSettings settings, OneDriveSyncBinding activeBinding)
        {
            return settings?.ShowLegacyOneDriveSync == true || activeBinding?.IsConfigured == true;
        }

        internal static BackupSyncResetResult PrepareBackupRestore(
            AppSettings settings, Guid databaseId, string modelKeyHash, bool resetWatermarks)
        {
            var cloud = settings.FindCloudSyncBinding(databaseId, modelKeyHash);
            var oneDrive = settings.FindOneDriveBinding(databaseId, modelKeyHash);
            var autoSyncPaused = cloud?.AutoSyncEnabled == true || oneDrive?.AutoSyncEnabled == true;
            if (cloud != null)
            {
                cloud.AutoSyncEnabled = false;
                if (resetWatermarks)
                {
                    cloud.LastPullWatermarkUtc = null;
                    cloud.LastPushWatermarkUtc = null;
                }
            }
            if (oneDrive != null)
            {
                oneDrive.AutoSyncEnabled = false;
                if (resetWatermarks)
                    oneDrive.LastPushWatermarkUtc = null;
            }
            return new BackupSyncResetResult
            {
                CloudBindingReset = resetWatermarks && cloud != null,
                OneDriveBindingReset = resetWatermarks && oneDrive != null,
                AutoSyncPaused = autoSyncPaused
            };
        }

        /// <summary>Cloud Sync binding is connected and runs background auto-sync.</summary>
        internal static bool IsCloudAutoSyncActive(CloudSyncBinding cloud)
        {
            return cloud != null && cloud.IsConfigured && cloud.AutoSyncEnabled;
        }

        /// <summary>OneDrive Channel binding is connected and runs background auto-sync.</summary>
        internal static bool IsOneDriveAutoSyncActive(OneDriveSyncBinding oneDrive)
        {
            return oneDrive?.IsConfigured == true && oneDrive.AutoSyncEnabled;
        }

        /// <summary>True when both transports are configured AND both have auto-sync enabled.</summary>
        internal static bool HasDualAutoSyncConflict(CloudSyncBinding cloud, OneDriveSyncBinding oneDrive)
        {
            return IsCloudAutoSyncActive(cloud) && IsOneDriveAutoSyncActive(oneDrive);
        }

        /// <summary>
        /// Deterministic resolution for persisted / migrated settings with both auto-syncs on:
        /// Cloud Sync keeps auto-sync and the OneDrive Channel is downgraded to manual-only.
        /// Inputs are never mutated; the result carries clones.
        /// </summary>
        internal static SyncTransportResolution ResolveActiveAutoSyncConflict(CloudSyncBinding cloud, OneDriveSyncBinding oneDrive)
        {
            if (!HasDualAutoSyncConflict(cloud, oneDrive))
            {
                return new SyncTransportResolution(false, cloud, oneDrive);
            }

            var downgraded = oneDrive.Clone();
            downgraded.AutoSyncEnabled = false;
            return new SyncTransportResolution(true, cloud.Clone(), downgraded);
        }

        /// <summary>
        /// Applies <see cref="ResolveActiveAutoSyncConflict"/> to the bindings stored for one database in
        /// <paramref name="settings"/> (in memory). Callers persist the settings when
        /// <see cref="SyncTransportResolution.ConflictResolved"/> is true and show a non-blocking notice.
        /// </summary>
        internal static SyncTransportResolution EnforceSingleAutoSyncTransport(AppSettings settings, Guid databaseId, string modelKeyHash)
        {
            if (settings == null)
            {
                return new SyncTransportResolution(false, null, null);
            }

            var resolution = ResolveActiveAutoSyncConflict(
                settings.FindCloudSyncBinding(databaseId, modelKeyHash),
                settings.FindOneDriveBinding(databaseId, modelKeyHash));
            if (resolution.ConflictResolved)
            {
                settings.UpsertOneDriveBinding(resolution.OneDrive);
            }

            return resolution;
        }

        /// <summary>
        /// A running coordinator persists its binding clone after every push/pull (watermarks). Its
        /// AutoSyncEnabled flag may be stale after the other transport switched it to manual, so the
        /// stored mode for the same channel wins; only watermarks flow from the coordinator.
        /// </summary>
        internal static void PreserveStoredAutoSyncMode(AppSettings settings, OneDriveSyncBinding updated)
        {
            if (settings == null || updated == null)
            {
                return;
            }

            Guid.TryParse(updated.DatabaseId, out var databaseId);
            var stored = settings.FindOneDriveBinding(databaseId, updated.ModelKeyHash);
            if (stored != null && stored.ChannelId == updated.ChannelId)
            {
                updated.AutoSyncEnabled = stored.AutoSyncEnabled;
            }
        }

        /// <summary>Cloud counterpart of <see cref="PreserveStoredAutoSyncMode(AppSettings, OneDriveSyncBinding)"/>.</summary>
        internal static void PreserveStoredAutoSyncMode(AppSettings settings, CloudSyncBinding updated)
        {
            if (settings == null || updated == null)
            {
                return;
            }

            Guid.TryParse(updated.DatabaseId, out var databaseId);
            var stored = settings.FindCloudSyncBinding(databaseId, updated.ModelKeyHash);
            if (stored != null
                && string.Equals(stored.ProjectId, updated.ProjectId, StringComparison.Ordinal)
                && string.Equals(stored.BuildingId, updated.BuildingId, StringComparison.Ordinal))
            {
                updated.AutoSyncEnabled = stored.AutoSyncEnabled;
            }
        }

        /// <summary>
        /// Connect-time guard: when the user turns on <paramref name="enabling"/> auto-sync while the
        /// other transport already auto-syncs, the other one must be switched to manual first.
        /// </summary>
        internal static bool RequiresSwitchToManual(SyncTransportKind enabling, bool enablingAutoSync, CloudSyncBinding cloud, OneDriveSyncBinding oneDrive)
        {
            if (!enablingAutoSync)
            {
                return false;
            }

            return enabling == SyncTransportKind.Cloud
                ? IsOneDriveAutoSyncActive(oneDrive)
                : IsCloudAutoSyncActive(cloud);
        }
    }

    internal sealed class BackupSyncResetResult
    {
        internal bool CloudBindingReset { get; set; }
        internal bool OneDriveBindingReset { get; set; }
        internal bool AutoSyncPaused { get; set; }
    }

    internal enum SyncTransportKind
    {
        Cloud = 0,
        OneDrive = 1
    }

    internal sealed class SyncTransportResolution
    {
        internal SyncTransportResolution(bool conflictResolved, CloudSyncBinding cloud, OneDriveSyncBinding oneDrive)
        {
            ConflictResolved = conflictResolved;
            Cloud = cloud;
            OneDrive = oneDrive;
        }

        /// <summary>True when OneDrive auto-sync was downgraded to manual-only to resolve a dual auto-sync.</summary>
        internal bool ConflictResolved { get; }

        internal CloudSyncBinding Cloud { get; }

        internal OneDriveSyncBinding OneDrive { get; }
    }
}
