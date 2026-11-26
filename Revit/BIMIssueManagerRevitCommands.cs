using System;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;
using BIMIssueManager.AddIn.Revit.Infrastructure;

namespace BIMIssueManager.AddIn.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class ToggleIssuesPaneCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var pane = commandData?.Application?.GetDockablePane(BIMIssueManagerRevitApp.PaneId);
            if (pane != null)
            {
                if (pane.IsShown())
                {
                    pane.Hide();
                }
                else
                {
                    pane.Show();
                }
            }

            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ZoomSelectedIssueCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var control = BIMIssueManagerRevitApp.DockableControl;
            var issue = control?.SelectedIssue;
            if (issue == null)
            {
                var pane = commandData?.Application?.GetDockablePane(BIMIssueManagerRevitApp.PaneId);
                pane?.Show();
                Autodesk.Revit.UI.TaskDialog.Show("BIM Issue Manager", Loc.Get("Revit.NoSelectionHint"));
                return Result.Succeeded;
            }

            control.JumpToIssue(issue);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SyncOneDriveNowCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            BIMIssueManagerRevitApp.DockableControl?.TriggerSyncNow(showFeedbackDialog: true);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ConfigureOneDriveFolderCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var pane = commandData?.Application?.GetDockablePane(BIMIssueManagerRevitApp.PaneId);
            pane?.Show();
            BIMIssueManagerRevitApp.DockableControl?.ShowOneDriveChannelDialog();
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class OpenRevitSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();

            var control = BIMIssueManagerRevitApp.DockableControl;
            if (control != null)
            {
                BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);
                control.OpenSettingsDialog();
                return Result.Succeeded;
            }

            using (var form = new SettingsForm())
            {
                if (form.ShowDialog() == DialogResult.OK && form.ResultSettings != null)
                {
                    Loc.ApplySettings(form.ResultSettings, true);
                }
            }

            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class ToggleRevitPushpinsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var control = BIMIssueManagerRevitApp.DockableControl;
            if (control != null)
            {
                control.TogglePushpins();
            }
            else if (BIMIssueManagerRevitApp.Bridge != null)
            {
                BIMIssueManagerRevitApp.Bridge.SetPushpinsEnabled(!BIMIssueManagerRevitApp.Bridge.PushpinsVisible);
            }

            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class PickRevitPushpinCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var pane = commandData?.Application?.GetDockablePane(BIMIssueManagerRevitApp.PaneId);
            pane?.Show();
            BIMIssueManagerRevitApp.DockableControl?.PickPushpinFromViewport();
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class CaptureRevitViewSnapshotCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var control = BIMIssueManagerRevitApp.DockableControl;
            if (control?.SelectedIssue == null)
            {
                var pane = commandData?.Application?.GetDockablePane(BIMIssueManagerRevitApp.PaneId);
                pane?.Show();
                Autodesk.Revit.UI.TaskDialog.Show("BIM Issue Manager", Loc.Get("Revit.NoSelectionHint"));
                return Result.Succeeded;
            }

            control.CaptureSnapshotForSelectedIssue();
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class CreateRevitIssueCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            RevitSqliteLoader.EnsureInitialized();
            BIMIssueManagerRevitApp.EnsureCommandQueueInitialized();
            BIMIssueManagerRevitApp.SyncActiveDocument(commandData?.Application?.ActiveUIDocument?.Document);

            var pane = commandData?.Application?.GetDockablePane(BIMIssueManagerRevitApp.PaneId);
            pane?.Show();
            BIMIssueManagerRevitApp.DockableControl?.StartNewIssueFromRevit();
            return Result.Succeeded;
        }
    }
}
