using System.Windows.Forms;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    /// <summary>
    /// R4 connect-time mutual exclusion shared by Navisworks (Sync Hub) and Revit (Cloud dialog /
    /// OneDrive Channel). Enforcement rules live in <see cref="SyncTransportPolicy"/>.
    /// </summary>
    internal static class SyncTransportPrompt
    {
        /// <summary>
        /// Call before connecting <paramref name="enabling"/> with auto-sync. When the other transport
        /// already auto-syncs, asks (EN/TH) to switch it to Manual. Yes persists the switch and returns
        /// true with <paramref name="switchedOther"/> set; No returns false (caller cancels the connect).
        /// Returns true without prompting when there is no conflict.
        /// </summary>
        internal static bool ConfirmSingleAutoSyncTransport(
            IWin32Window owner,
            string caption,
            IssueDatabase database,
            SyncTransportKind enabling,
            bool enablingAutoSync,
            out bool switchedOther)
        {
            switchedOther = false;
            if (database == null || database.Owner == null)
            {
                return true;
            }

            var settings = Loc.GetCurrentSettings();
            var cloud = settings.FindCloudSyncBinding(database.Owner.DatabaseId, database.ModelKeyHash);
            var oneDrive = settings.FindOneDriveBinding(database.Owner.DatabaseId, database.ModelKeyHash);
            if (!SyncTransportPolicy.RequiresSwitchToManual(enabling, enablingAutoSync, cloud, oneDrive))
            {
                return true;
            }

            var message = Loc.Get(enabling == SyncTransportKind.Cloud
                ? "SyncTransport.ConfirmCloudOverOneDrive"
                : "SyncTransport.ConfirmOneDriveOverCloud");
            if (MessageBox.Show(owner, message, caption, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return false;
            }

            if (enabling == SyncTransportKind.Cloud)
            {
                var manual = oneDrive.Clone();
                manual.AutoSyncEnabled = false;
                settings.UpsertOneDriveBinding(manual);
            }
            else
            {
                var manual = cloud.Clone();
                manual.AutoSyncEnabled = false;
                settings.UpsertCloudSyncBinding(manual);
            }

            Loc.ApplySettings(settings, true);
            switchedOther = true;
            return true;
        }

        /// <summary>
        /// Startup / coordinator-init guard: persists the deterministic resolution (Cloud keeps auto-sync,
        /// OneDrive becomes manual) and returns the localized notice to show, or null when nothing changed.
        /// </summary>
        internal static string EnforceOnStartup(IssueDatabase database)
        {
            if (database == null || database.Owner == null)
            {
                return null;
            }

            var settings = Loc.GetCurrentSettings();
            var resolution = SyncTransportPolicy.EnforceSingleAutoSyncTransport(settings, database.Owner.DatabaseId, database.ModelKeyHash);
            if (!resolution.ConflictResolved)
            {
                return null;
            }

            Loc.ApplySettings(settings, true);
            return Loc.Get("SyncTransport.StartupResolvedNotice");
        }
    }
}
