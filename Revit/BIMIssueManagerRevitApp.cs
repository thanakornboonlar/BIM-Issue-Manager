using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using BIMIssueManager.AddIn.Presentation.Localization;
using BIMIssueManager.AddIn.Revit.Events;
using BIMIssueManager.AddIn.Revit.Infrastructure;
using BIMIssueManager.AddIn.Revit.Presentation;
using BIMIssueManager.AddIn.Revit.Spatial;

namespace BIMIssueManager.AddIn.Revit
{
    public sealed class BIMIssueManagerRevitApp : IExternalApplication
    {
        public static readonly DockablePaneId PaneId =
            new DockablePaneId(new Guid("D8A4B3C1-7E2F-49D1-B4A2-91F5D6E0A217"));

        internal static RevitAsyncCommandQueue CommandQueue { get; private set; }
        internal static RevitCoordinateBridge Bridge { get; private set; }
        internal static RevitIssueManagerControl DockableControl { get; private set; }
        private static RevitDockablePaneHost _paneHost;
        private static RibbonItem _legacyOneDriveRibbonItem;

        private static string _pendingClosingDocKey = string.Empty;

        internal static void UpdateOneDriveRibbonVisibility(bool visible)
        {
            if (_legacyOneDriveRibbonItem != null && _legacyOneDriveRibbonItem.Visible != visible)
                _legacyOneDriveRibbonItem.Visible = visible;
        }

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                RevitSqliteLoader.EnsureInitialized();
                Loc.EnsureInitialized();

                CommandQueue = new RevitAsyncCommandQueue();
                Bridge = new RevitCoordinateBridge(CommandQueue);
                DockableControl = new RevitIssueManagerControl(Bridge);
                _paneHost = new RevitDockablePaneHost(DockableControl);

                try
                {
                    CommandQueue.Initialize();
                }
                catch
                {
                    // ExternalEvent.Create succeeds when ApplicationInitialized / ViewActivated / Command runs.
                }

                application.RegisterDockablePane(PaneId, Loc.Get("Revit.PaneTitle"), _paneHost);
                Bridge.RegisterPushpinServer();
                BuildRibbon(application);

                application.ControlledApplication.ApplicationInitialized += OnApplicationInitialized;
                application.ControlledApplication.DocumentOpened += OnDocumentOpened;
                application.ControlledApplication.DocumentClosing += OnDocumentClosing;
                application.ControlledApplication.DocumentClosed += OnDocumentClosed;
                application.ControlledApplication.DocumentSaved += OnDocumentSaved;
                application.ControlledApplication.DocumentSavedAs += OnDocumentSavedAs;
                application.ViewActivated += OnViewActivated;

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                LogStartupError(ex);
                try
                {
                    Autodesk.Revit.UI.TaskDialog.Show(
                        "BIM Issue Manager Startup Error",
                        ex.Message + Environment.NewLine + Environment.NewLine + ex);
                }
                catch
                {
                }

                return Result.Failed;
            }
        }

        private static void LogStartupError(Exception ex)
        {
            try
            {
                var logPath = Path.Combine(Path.GetTempPath(), "BIMIssueManagerRevit.log");
                File.AppendAllText(
                    logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + ex + Environment.NewLine);
            }
            catch
            {
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            application.ControlledApplication.ApplicationInitialized -= OnApplicationInitialized;
            application.ControlledApplication.DocumentOpened -= OnDocumentOpened;
            application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
            application.ControlledApplication.DocumentClosed -= OnDocumentClosed;
            application.ControlledApplication.DocumentSaved -= OnDocumentSaved;
            application.ControlledApplication.DocumentSavedAs -= OnDocumentSavedAs;
            application.ViewActivated -= OnViewActivated;

            CommandQueue?.Clear();
            Bridge?.UnregisterPushpinServer();
            DockableControl?.Dispose();
            DockableControl = null;
            _legacyOneDriveRibbonItem = null;
            Bridge = null;
            _paneHost = null;
            return Result.Succeeded;
        }

        internal static void EnsureCommandQueueInitialized()
        {
            try
            {
                CommandQueue?.Initialize();
            }
            catch
            {
            }
        }

        internal static void SyncActiveDocument(Document doc)
        {
            Bridge?.UpdateActiveDocument(doc);
            if (DockableControl == null)
            {
                return;
            }

            if (doc == null || doc.IsFamilyDocument)
            {
                DockableControl.AttachToDocument(string.Empty, doc?.Title ?? string.Empty);
                return;
            }

            var key = doc.PathName;
            if (string.IsNullOrWhiteSpace(key))
            {
                var safeTitle = string.IsNullOrWhiteSpace(doc.Title) ? "DetachedModel" : doc.Title.Trim();
                foreach (var ch in Path.GetInvalidFileNameChars())
                {
                    safeTitle = safeTitle.Replace(ch, '_');
                }

                if (!safeTitle.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
                {
                    safeTitle += ".rvt";
                }

                var detachedDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMIssueManager",
                    "DetachedModels");
                try
                {
                    Directory.CreateDirectory(detachedDir);
                }
                catch
                {
                }

                key = Path.Combine(detachedDir, safeTitle);
            }

            var displayName = string.IsNullOrWhiteSpace(doc.PathName)
                ? (doc.Title ?? string.Empty)
                : Path.GetFileName(doc.PathName);
            DockableControl.AttachToDocument(key, displayName);
        }

        private static void OnApplicationInitialized(object sender, ApplicationInitializedEventArgs e)
        {
            EnsureCommandQueueInitialized();
        }

        private static void OnDocumentOpened(object sender, DocumentOpenedEventArgs e)
        {
            EnsureCommandQueueInitialized();
            SyncActiveDocument(e?.Document);
        }

        private static void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            EnsureCommandQueueInitialized();
            SyncActiveDocument(e?.CurrentActiveView?.Document);
        }

        private static void OnDocumentClosing(object sender, DocumentClosingEventArgs e)
        {
            var closingDocument = e?.Document;
            var closingKey = closingDocument?.PathName;
            if (string.IsNullOrWhiteSpace(closingKey))
                closingKey = closingDocument?.Title;
            _pendingClosingDocKey = closingKey ?? string.Empty;
        }

        private static void OnDocumentClosed(object sender, DocumentClosedEventArgs e)
        {
            if (DockableControl == null)
            {
                _pendingClosingDocKey = string.Empty;
                return;
            }

            if (e != null && e.Status != RevitAPIEventStatus.Succeeded)
            {
                _pendingClosingDocKey = string.Empty;
                return;
            }

            var closingKey = _pendingClosingDocKey;
            _pendingClosingDocKey = string.Empty;
            if (!string.IsNullOrWhiteSpace(closingKey)
                && string.Equals(closingKey, Bridge?.ActiveDocumentKey, StringComparison.OrdinalIgnoreCase))
            {
                Bridge?.UpdateActiveDocument(null);
                DockableControl.AttachToDocument(string.Empty, string.Empty);
            }

            CommandQueue?.Enqueue(uiApp =>
            {
                var nextDoc = uiApp?.ActiveUIDocument?.Document;
                if (nextDoc != null)
                {
                    SyncActiveDocument(nextDoc);
                }
            });
        }

        private static void OnDocumentSaved(object sender, DocumentSavedEventArgs e)
        {
            EnsureCommandQueueInitialized();
            if (e?.Document != null)
            {
                SyncActiveDocument(e.Document);
            }
        }

        private static void OnDocumentSavedAs(object sender, DocumentSavedAsEventArgs e)
        {
            EnsureCommandQueueInitialized();
            if (e?.Document != null)
            {
                SyncActiveDocument(e.Document);
            }
        }

        private static void BuildRibbon(UIControlledApplication application)
        {
            var tabName = Loc.Get("Revit.TabName");
            try
            {
                application.CreateRibbonTab(tabName);
            }
            catch
            {
                // Tab may already exist across reloads.
            }

            var panel = application.CreateRibbonPanel(tabName, Loc.Get("Revit.PanelName"));
            var assemblyPath = Assembly.GetExecutingAssembly().Location;

            var toggleData = new PushButtonData(
                "BIMIssueManager_Revit_TogglePane",
                Loc.Get("Revit.RibbonTogglePane"),
                assemblyPath,
                typeof(ToggleIssuesPaneCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonTogglePaneTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo32.png")
            };
            panel.AddItem(toggleData);

            var newIssueData = new PushButtonData(
                "BIMIssueManager_Revit_NewIssue",
                Loc.Get("RevitNew.RibbonLabel"),
                assemblyPath,
                typeof(CreateRevitIssueCommand).FullName)
            {
                ToolTip = Loc.Get("RevitNew.RibbonTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo32.png")
            };
            panel.AddItem(newIssueData);

            var zoomData = new PushButtonData(
                "BIMIssueManager_Revit_ZoomIssue",
                Loc.Get("Revit.RibbonZoomSelected"),
                assemblyPath,
                typeof(ZoomSelectedIssueCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonZoomSelectedTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo32.png")
            };
            panel.AddItem(zoomData);

            var pushpinsData = new PushButtonData(
                "BIMIssueManager_Revit_Pushpins",
                Loc.Get("Revit.RibbonPushpins"),
                assemblyPath,
                typeof(ToggleRevitPushpinsCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonPushpinsTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo32.png")
            };
            panel.AddItem(pushpinsData);

            var pickPinData = new PushButtonData(
                "BIMIssueManager_Revit_PickPin",
                Loc.Get("Revit.RibbonPickPin"),
                assemblyPath,
                typeof(PickRevitPushpinCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonPickPinTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo32.png")
            };
            panel.AddItem(pickPinData);

            var capture3dData = new PushButtonData(
                "BIMIssueManager_Revit_Capture3D",
                Loc.Get("Revit.RibbonCapture3D"),
                assemblyPath,
                typeof(CaptureRevitViewSnapshotCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonCapture3DTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo32.png")
            };
            panel.AddItem(capture3dData);

            panel.AddSeparator();

            var syncData = new PushButtonData(
                "BIMIssueManager_Revit_SyncNow",
                Loc.Get("Revit.RibbonSyncNow"),
                assemblyPath,
                typeof(SyncOneDriveNowCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonSyncNowTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.RibbonLogo32.png")
            };

            var oneDriveData = new PushButtonData(
                "BIMIssueManager_Revit_OneDrive",
                Loc.Get("Revit.RibbonOneDrive"),
                assemblyPath,
                typeof(ConfigureOneDriveFolderCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonOneDriveTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo32.png")
            };

            var settingsData = new PushButtonData(
                "BIMIssueManager_Revit_Settings",
                Loc.Get("Revit.RibbonSettings"),
                assemblyPath,
                typeof(OpenRevitSettingsCommand).FullName)
            {
                ToolTip = Loc.Get("Revit.RibbonSettingsTip"),
                Image = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo16.png"),
                LargeImage = LoadEmbeddedBitmap("BIMIssueManager.AddIn.Resources.BIMIssueManagerLogo32.png")
            };

            panel.AddItem(syncData);
            _legacyOneDriveRibbonItem = panel.AddItem(oneDriveData);
            UpdateOneDriveRibbonVisibility(DockableControl?.ShouldShowLegacyOneDriveUi() == true);
            panel.AddItem(settingsData);
        }

        private static BitmapImage LoadEmbeddedBitmap(string resourceName)
        {
            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                using (var stream = assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    var image = new BitmapImage();
                    image.BeginInit();
                    image.StreamSource = stream;
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
