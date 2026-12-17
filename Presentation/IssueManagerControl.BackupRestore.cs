using System;
using System.Data.Common;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using BIMIssueManager.AddIn.Infrastructure.Sync;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn.Presentation
{
    public sealed partial class IssueManagerControl
    {
        private async void BackupButton_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dialog = new SaveFileDialog
                {
                    AddExtension = true,
                    DefaultExt = "bimbackup",
                    FileName = "BIMIssueManager.bimbackup",
                    Filter = Loc.Text("BIM Issue Manager backup (*.bimbackup)|*.bimbackup", "ไฟล์สำรอง BIM Issue Manager (*.bimbackup)|*.bimbackup"),
                    OverwritePrompt = true,
                    Title = Loc.Text("Back up BIM Issue Manager data", "สำรองข้อมูล BIM Issue Manager")
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var previousCountText = _countLabel.Text;
                    Exception operationError = null;
                    Enabled = false;
                    UseWaitCursor = true;
                    _countLabel.Text = Loc.Text("Creating backup...", "กำลังสำรองข้อมูล...");
                    try
                    {
                        var destination = dialog.FileName;
                        await Task.Run(() => _backupService.CreateBackup(destination));
                    }
                    catch (Exception exception) when (IsBackupOperationError(exception))
                    {
                        operationError = exception;
                    }
                    finally
                    {
                        if (!IsControlDisposingOrDisposed())
                        {
                            Enabled = true;
                            UseWaitCursor = false;
                            _countLabel.Text = previousCountText;
                        }
                    }

                    if (IsControlDisposingOrDisposed())
                    {
                        return;
                    }

                    if (operationError != null)
                    {
                        ShowBackupError(operationError);
                        return;
                    }

                    MessageBox.Show(
                        this,
                        Loc.Text(
                            "The issue database and attached snapshots were backed up successfully.",
                            "สำรองฐานข้อมูลประเด็นและรูปภาพแนบสำเร็จแล้ว"),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception exception)
            {
                if (!IsControlDisposingOrDisposed())
                {
                    MessageBox.Show(
                        this,
                        Loc.TextFormat("An unexpected error occurred during backup: {0}", "เกิดข้อผิดพลาดระหว่างการสำรองข้อมูล: {0}", exception.Message),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
        }

        private async void RestoreButton_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dialog = new OpenFileDialog
                {
                    CheckFileExists = true,
                    DefaultExt = "bimbackup",
                    Filter = Loc.Text("BIM Issue Manager backup (*.bimbackup)|*.bimbackup", "ไฟล์สำรอง BIM Issue Manager (*.bimbackup)|*.bimbackup"),
                    Title = Loc.Text("Restore BIM Issue Manager data", "กู้คืนข้อมูล BIM Issue Manager")
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }

                    var database = _database;
                    var backupService = _backupService;
                    if (database == null || backupService == null)
                        return;
                    var databaseId = database.Owner.DatabaseId;
                    var modelKeyHash = database.ModelKeyHash;
                    var settings = Loc.GetCurrentSettings();
                    var hasSyncBinding = settings.FindCloudSyncBinding(databaseId, modelKeyHash) != null ||
                        settings.FindOneDriveBinding(databaseId, modelKeyHash) != null;
                    var confirmation = MessageBox.Show(
                        this,
                        Loc.Text(
                            "Restoring this backup will replace all current issues and attached snapshots for this model. The current data will first be saved to a safety backup in the model data folder. Continue?",
                            "การกู้คืนไฟล์สำรองนี้จะเขียนทับประเด็นและรูปภาพทั้งหมดของโมเดลปัจจุบัน โดยระบบจะสำรองข้อมูลเดิมเก็บไว้ในโฟลเดอร์ข้อมูลโมเดลให้อัตโนมัติ ต้องการดำเนินการต่อหรือไม่?")
                            + (hasSyncBinding ? Environment.NewLine + Environment.NewLine + Loc.Get("Restore.SyncWarning") : string.Empty),
                        Loc.Text("Confirm restore", "ยืนยันการกู้คืนข้อมูล"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);
                    if (confirmation != DialogResult.Yes)
                    {
                        return;
                    }

                    var previousCountText = _countLabel.Text;
                    Exception operationError = null;
                    string safetyBackup = null;
                    BackupSyncResetResult syncReset = null;
                    var autoSyncPaused = false;
                    Enabled = false;
                    UseWaitCursor = true;
                    _countLabel.Text = Loc.Text("Restoring backup...", "กำลังกู้คืนข้อมูล...");
                    try
                    {
                        var source = dialog.FileName;
                        DisposeCloudAutoSync();
                        DisposeOneDriveAutoSync();
                        settings = Loc.GetCurrentSettings();
                        var paused = SyncTransportPolicy.PrepareBackupRestore(settings, databaseId, modelKeyHash, resetWatermarks: false);
                        if (paused.AutoSyncPaused)
                        {
                            Loc.ApplySettings(settings, throwOnSaveFailure: true);
                            autoSyncPaused = true;
                        }

                        safetyBackup = await Task.Run(() => backupService.RestoreBackup(source));
                        settings = Loc.GetCurrentSettings();
                        syncReset = SyncTransportPolicy.PrepareBackupRestore(settings, databaseId, modelKeyHash, resetWatermarks: true);
                        if (syncReset.CloudBindingReset || syncReset.OneDriveBindingReset)
                            Loc.ApplySettings(settings, throwOnSaveFailure: true);
                    }
                    catch (Exception exception) when (IsBackupOperationError(exception))
                    {
                        operationError = exception;
                    }
                    finally
                    {
                        if (!IsControlDisposingOrDisposed())
                        {
                            Enabled = true;
                            UseWaitCursor = false;
                            _countLabel.Text = previousCountText;
                        }
                    }

                    if (IsControlDisposingOrDisposed() || _database != database)
                        return;

                    if (operationError != null && safetyBackup != null)
                    {
                        ReloadIssues();
                        MessageBox.Show(this, Loc.Get("Restore.SyncSettingsFailed") + Environment.NewLine + operationError.Message
                            + Environment.NewLine + safetyBackup, Loc.Get("Common.AppTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    ConfigureOneDriveAutoSync();
                    ConfigureCloudAutoSync();
                    if (operationError != null)
                    {
                        ShowBackupError(operationError, autoSyncPaused ? Loc.Get("Restore.ManualSync") : null);
                        return;
                    }

                    var sqliteSyncReset = backupService.LastRestoreSyncReset;
                    ReloadIssues();
                    MessageBox.Show(
                        this,
                        Loc.Text("The backup was restored successfully.", "กู้คืนข้อมูลจากไฟล์สำรองสำเร็จแล้ว")
                            + Environment.NewLine
                            + Loc.Text("Safety backup: ", "ไฟล์สำรองเพื่อความปลอดภัย: ")
                            + safetyBackup
                            + (syncReset.CloudBindingReset
                                ? Environment.NewLine + Loc.Get("Restore.CloudWatermarksReset")
                                : (sqliteSyncReset != null && sqliteSyncReset.HasAnyReset
                                    ? Environment.NewLine + Loc.Get("Restore.CloudSqliteStateReset")
                                    : string.Empty))
                            + (syncReset.OneDriveBindingReset ? Environment.NewLine + Loc.Get("Restore.OneDriveWatermarkReset") : string.Empty)
                            + (syncReset.CloudBindingReset || syncReset.OneDriveBindingReset
                                ? Environment.NewLine + Loc.Get("Restore.ManualSync") : string.Empty),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception exception)
            {
                if (!IsControlDisposingOrDisposed())
                {
                    MessageBox.Show(
                        this,
                        Loc.TextFormat("An unexpected error occurred during restore: {0}", "เกิดข้อผิดพลาดระหว่างการกู้คืนข้อมูล: {0}", exception.Message),
                        Loc.Get("Common.AppTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
        }

        private static bool IsBackupOperationError(Exception exception)
        {
            return exception is DbException
                || exception is InvalidDataException
                || exception is UnauthorizedAccessException
                || exception is IOException
                || exception is ArgumentException
                || exception is InvalidOperationException
                || exception is System.Xml.XmlException
                || exception is FormatException;
        }

        private void ShowBackupError(Exception exception, string details = null)
        {
            MessageBox.Show(
                this,
                Loc.Text("The backup operation failed.", "การสำรอง/กู้คืนข้อมูลล้มเหลว") + Environment.NewLine + exception.Message
                    + (details == null ? string.Empty : Environment.NewLine + details),
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
