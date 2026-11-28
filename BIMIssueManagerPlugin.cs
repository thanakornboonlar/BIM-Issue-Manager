
using Autodesk.Navisworks.Api.Plugins;
using System;
using System.Collections;
using System.Data.Common;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation;
using BIMIssueManager.AddIn.Presentation.Localization;

namespace BIMIssueManager.AddIn
{
    [Plugin(
        "BIMIssueManager",
        "BIMI",
        DisplayName = "BIM Issue Manager"
    )]
    [RibbonLayout("BIMIssueManagerRibbon.xaml")]
    [RibbonTab(
        "ID_BIMIssueManager_Tab",
        DisplayName = "BIM Issue Manager"
    )]
    [Command(
        "ID_BIMIssueManager_Open",
        DisplayName = "BIM Issue Manager",
        ToolTip = "Open BIM Issue Manager"
    )]
    [Command(
        "ID_BIMIssueManager_About",
        DisplayName = "About",
        ToolTip = "About BIM Issue Manager — version, storage diagnostics, user manual & changelog"
    )]
    public class BIMIssueManagerPlugin : CommandHandlerPlugin
    {
        private const string OpenIssueManagerCommandId =
            "ID_BIMIssueManager_Open";
        private const string AboutCommandId =
            "ID_BIMIssueManager_About";

        public override int ExecuteCommand(
            string commandId,
            params string[] parameters)
        {
            try
            {
                if (string.Equals(
                    commandId,
                    OpenIssueManagerCommandId,
                    StringComparison.Ordinal))
                {
                    return OpenIssueManager();
                }

                if (string.Equals(
                    commandId,
                    AboutCommandId,
                    StringComparison.Ordinal))
                {
                    return OpenAboutDialog();
                }

                return 0;
            }
            catch (Exception exception)
            {
                ShowStartupError(exception);
                return 0;
            }
        }

        public override CommandState CanExecuteCommand(string commandId)
        {
            var isOpenIssueManagerCommand = string.Equals(
                commandId,
                OpenIssueManagerCommandId,
                StringComparison.Ordinal);
            var isAboutCommand = string.Equals(
                commandId,
                AboutCommandId,
                StringComparison.Ordinal);

            if (isOpenIssueManagerCommand || isAboutCommand)
            {
                EnsureRibbonIcon();
            }

            var isChecked = false;
            if (isOpenIssueManagerCommand)
            {
                try
                {
                    var pluginRecord = Autodesk.Navisworks.Api.Application.Plugins
                        .FindPlugin("BIMIssueManagerDockPane.BIMI");
                    if (pluginRecord != null && pluginRecord.IsLoaded && pluginRecord.LoadedPlugin is DockPanePlugin dockPane)
                    {
                        isChecked = dockPane.Visible;
                    }
                }
                catch { }
            }

            var supported = isOpenIssueManagerCommand || isAboutCommand;
            return new CommandState
            {
                IsEnabled = supported,
                IsVisible = supported,
                IsChecked = isChecked
            };
        }

        public override bool CanExecuteRibbonTab(string ribbonTabId)
        {
            if (string.Equals(
                ribbonTabId,
                "ID_BIMIssueManager_Tab",
                StringComparison.Ordinal))
            {
                EnsureRibbonIcon();
                return true;
            }

            return false;
        }

        private static bool _ribbonIconHooked;
        private static bool _openRibbonIconApplied;
        private static bool _aboutRibbonIconApplied;
        private static bool _ribbonIconApplied => _openRibbonIconApplied && _aboutRibbonIconApplied;
        private static int _ribbonIconAttempts;
        private static Timer _ribbonIconTimer;

        // The ribbon XAML is parsed before this assembly is loaded, so the icon
        // is applied here once the ribbon items exist. Retried for a few seconds
        // because the ribbon can be built after the plugin is loaded.
        private static void EnsureRibbonIcon()
        {
            if (_ribbonIconHooked)
            {
                return;
            }

            _ribbonIconHooked = true;
            try
            {
                AppDomain.CurrentDomain.ProcessExit -= OnAppDomainProcessExit;
                AppDomain.CurrentDomain.ProcessExit += OnAppDomainProcessExit;
            }
            catch
            {
            }

            try
            {
                Autodesk.Windows.ComponentManager.ItemInitialized +=
                    RibbonItemInitialized;
            }
            catch (Exception)
            {
            }

            if (TryApplyRibbonIcon())
            {
                return;
            }

            try
            {
                var timer = new Timer { Interval = 400 };
                timer.Tick += RibbonIconTimerTick;
                _ribbonIconTimer = timer;
                timer.Start();
            }
            catch (Exception)
            {
                WriteRibbonIconLog("could not start retry timer");
            }
        }

        private static void RibbonIconTimerTick(object sender, EventArgs e)
        {
            _ribbonIconAttempts++;
            if (TryApplyRibbonIcon())
            {
                StopRibbonIconTimer();
                return;
            }

            if (_ribbonIconAttempts >= 25)
            {
                StopRibbonIconTimer();
                WriteRibbonIconLog(
                    "gave up after " + _ribbonIconAttempts + " attempts: "
                    + DescribeRibbon());
            }
        }

        private static void OnAppDomainProcessExit(object sender, EventArgs e)
        {
            try
            {
                StopRibbonIconTimer();
            }
            catch
            {
            }

            try
            {
                Autodesk.Windows.ComponentManager.ItemInitialized -= RibbonItemInitialized;
            }
            catch
            {
            }
        }

        private static void StopRibbonIconTimer()
        {
            var timer = _ribbonIconTimer;
            _ribbonIconTimer = null;
            if (timer == null)
            {
                return;
            }

            try
            {
                timer.Stop();
            }
            catch
            {
            }

            timer.Tick -= RibbonIconTimerTick;
            timer.Dispose();
        }

        private static void RibbonItemInitialized(
            object sender,
            Autodesk.Windows.RibbonItemEventArgs e)
        {
            var button = e.Item as Autodesk.Windows.RibbonButton;
            if (button == null)
            {
                return;
            }

            if (IsOpenIssueManagerButton(button))
            {
                ApplyOpenButtonIcon(button);
            }
            else if (IsAboutButton(button))
            {
                ApplyAboutButtonIcon(button);
            }
        }

        private static bool TryApplyRibbonIcon()
        {
            if (_ribbonIconApplied)
            {
                return true;
            }

            try
            {
                var ribbon = Autodesk.Windows.ComponentManager.Ribbon;
                if (ribbon == null)
                {
                    return false;
                }

                foreach (Autodesk.Windows.RibbonTab tab in ribbon.Tabs)
                {
                    foreach (Autodesk.Windows.RibbonPanel panel in tab.Panels)
                    {
                        var source = panel.Source;
                        if (source == null)
                        {
                            continue;
                        }

                        ApplyIconToItems(source.Items);
                    }
                }

                return _ribbonIconApplied;
            }
            catch (Exception exception)
            {
                WriteRibbonIconLog("walk failed: " + exception.GetType().Name);
            }

            return false;
        }

        private static void ApplyIconToItems(IEnumerable items)
        {
            if (items == null)
            {
                return;
            }

            foreach (var entry in items)
            {
                if (entry == null)
                {
                    continue;
                }

                var button = entry as Autodesk.Windows.RibbonButton;
                if (button != null)
                {
                    if (IsOpenIssueManagerButton(button))
                    {
                        ApplyOpenButtonIcon(button);
                    }
                    else if (IsAboutButton(button))
                    {
                        ApplyAboutButtonIcon(button);
                    }
                }

                var itemsProperty = entry.GetType().GetProperty("Items");
                if (itemsProperty == null)
                {
                    continue;
                }

                var children = itemsProperty.GetValue(entry, null) as IEnumerable;
                if (children != null)
                {
                    ApplyIconToItems(children);
                }
            }
        }

        private static bool IsOpenIssueManagerButton(
            Autodesk.Windows.RibbonButton button)
        {
            var id = button.Id ?? string.Empty;
            if (string.Equals(id, AboutCommandId, StringComparison.Ordinal))
            {
                return false;
            }

            if (string.Equals(id, OpenIssueManagerCommandId, StringComparison.Ordinal))
            {
                return true;
            }

            if (id.IndexOf("BIMIssueManager", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            var text = button.Text ?? string.Empty;
            return text.IndexOf("BIM Issue Manager", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsAboutButton(
            Autodesk.Windows.RibbonButton button)
        {
            var id = button.Id ?? string.Empty;
            return string.Equals(id, AboutCommandId, StringComparison.Ordinal);
        }

        private static void ApplyOpenButtonIcon(Autodesk.Windows.RibbonButton button)
        {
            try
            {
                button.Size = Autodesk.Windows.RibbonItemSize.Large;
                button.Orientation = System.Windows.Controls.Orientation.Vertical;
                button.ShowImage = true;
                button.ShowText = true;

                // The layout XAML already points at ..\Images\* so the host shows
                // the logo as soon as the tab is built. The embedded copies are a
                // fallback for the case where the host could not resolve them.
                if (button.Image == null)
                {
                    button.Image = LoadRibbonImage("RibbonLogo16.png");
                }

                if (button.LargeImage == null)
                {
                    // The large ribbon slot is 32x32 when UseOriginalImageSize is
                    // off, so the 32 px asset stays pixel crisp there.
                    button.LargeImage = LoadRibbonImage("RibbonLogo32.png")
                        ?? LoadRibbonImage("RibbonLogo48.png");
                }

                _openRibbonIconApplied = button.LargeImage != null || button.Image != null;
            }
            catch (Exception exception)
            {
                WriteRibbonIconLog("apply open icon failed: " + exception.GetType().Name);
            }
        }

        private static void ApplyAboutButtonIcon(Autodesk.Windows.RibbonButton button)
        {
            try
            {
                button.Size = Autodesk.Windows.RibbonItemSize.Large;
                button.Orientation = System.Windows.Controls.Orientation.Vertical;
                button.ShowImage = true;
                button.ShowText = true;

                if (button.Image == null)
                {
                    button.Image = LoadRibbonImage("About16.png");
                }

                if (button.LargeImage == null)
                {
                    button.LargeImage = LoadRibbonImage("About32.png");
                }

                _aboutRibbonIconApplied = button.LargeImage != null || button.Image != null;
            }
            catch (Exception exception)
            {
                WriteRibbonIconLog("apply about icon failed: " + exception.GetType().Name);
            }
        }

        // Temporary diagnostics for the ribbon icon: %LOCALAPPDATA%\BIMIssueManager\ribbon-icon.log
        private static string DescribeRibbon()
        {
            try
            {
                var ribbon = Autodesk.Windows.ComponentManager.Ribbon;
                if (ribbon == null)
                {
                    return "ribbon=null";
                }

                var tabs = 0;
                var panels = 0;
                var items = 0;
                var buttons = new System.Text.StringBuilder();
                foreach (Autodesk.Windows.RibbonTab tab in ribbon.Tabs)
                {
                    tabs++;
                    foreach (Autodesk.Windows.RibbonPanel panel in tab.Panels)
                    {
                        panels++;
                        var source = panel.Source;
                        if (source == null)
                        {
                            continue;
                        }

                        items += source.Items.Count;
                        foreach (var entry in source.Items)
                        {
                            var button = entry as Autodesk.Windows.RibbonButton;
                            if (button != null)
                            {
                                buttons.Append('[')
                                    .Append(button.Id)
                                    .Append('|')
                                    .Append(button.Text)
                                    .Append(']');
                            }
                            else if (entry != null)
                            {
                                buttons.Append('<')
                                    .Append(entry.GetType().Name)
                                    .Append('>');
                            }
                        }
                    }
                }

                return string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "tabs={0} panels={1} items={2} entries={3}",
                    tabs,
                    panels,
                    items,
                    buttons);
            }
            catch (Exception exception)
            {
                return "describe failed: " + exception.GetType().Name;
            }
        }

        private static void WriteRibbonIconLog(string message)
        {
            try
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMIssueManager");
                Directory.CreateDirectory(folder);
                File.AppendAllText(
                    Path.Combine(folder, "ribbon-icon.log"),
                    DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
            }
            catch (Exception)
            {
            }
        }

        private static ImageSource LoadRibbonImage(string fileName)
        {
            var stream = typeof(BIMIssueManagerPlugin).Assembly
                .GetManifestResourceStream(
                    "BIMIssueManager.AddIn.Resources." + fileName);
            if (stream == null)
            {
                return null;
            }

            using (stream)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }

        internal static int OpenIssueManager()
        {
            return OpenIssueManager(toggleIfVisible: true, selectIssueId: null);
        }

        internal static int OpenAboutDialog()
        {
            Loc.EnsureInitialized();
            EnsureSqliteReady();

            var db = BIMIssueManagerDockPanePlugin.ActiveDatabase;
            using (var dialog = new AboutForm(db))
            {
                IWin32Window owner = null;
                try
                {
                    owner = Autodesk.Navisworks.Api.Application.Gui?.MainWindow;
                }
                catch
                {
                    owner = null;
                }

                if (owner != null)
                {
                    dialog.ShowDialog(owner);
                }
                else
                {
                    dialog.StartPosition = FormStartPosition.CenterScreen;
                    dialog.ShowDialog();
                }
            }

            return 0;
        }

        internal static int OpenIssueManager(bool toggleIfVisible, Guid? selectIssueId = null)
        {
            try
            {
                var pluginRecord = Autodesk.Navisworks.Api.Application.Plugins
                    .FindPlugin("BIMIssueManagerDockPane.BIMI");

                if (pluginRecord != null && pluginRecord is DockPanePluginRecord dockRecord && dockRecord.IsEnabled)
                {
                    if (dockRecord.LoadedPlugin == null)
                    {
                        dockRecord.LoadPlugin();
                    }

                    var dockPane = dockRecord.LoadedPlugin as DockPanePlugin;
                    if (dockPane != null)
                    {
                        var nextVisible = toggleIfVisible ? !dockPane.Visible : true;
                        dockPane.Visible = nextVisible;
                        if (nextVisible)
                        {
                            dockPane.ActivatePane();
                            if (dockPane is BIMIssueManagerDockPanePlugin bimDockPane)
                            {
                                bimDockPane.Control?.AttachToActiveDocument(selectIssueId);
                            }
                        }
                        return 0;
                    }
                }
            }
            catch (Exception exception)
            {
                ShowStartupError(exception);
            }

            return 0;
        }

        internal static void EnsureSqliteReady()
        {
            LoadSqliteProvider();
        }

        internal static IssueDatabase CreateIssueDatabase(string modelKey)
        {
            EnsureSqliteReady();
            return new IssueDatabase(modelKey);
        }

        private static void LoadSqliteProvider()
        {
            var pluginDirectory = Path.GetDirectoryName(
                Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrWhiteSpace(pluginDirectory))
            {
                throw new InvalidOperationException(
                    "The BIM Issue Manager plug-in folder could not be determined.");
            }

            var providerPath = Path.Combine(pluginDirectory, "System.Data.SQLite.dll");
            if (!File.Exists(providerPath))
            {
                throw new FileNotFoundException(
                    "The SQLite provider is missing from the BIM Issue Manager plug-in folder.",
                    providerPath);
            }

            // SQLite.Interop.dll (the native shim) must sit next to System.Data.SQLite.dll
            // so the CLR can find it regardless of the host process working directory.
            // The NuGet package places it in an x64\ sub-folder; flatten it here at
            // runtime so it is always discovered even when Navisworks changes the CWD.
            EnsureSqliteInteropFlattened(pluginDirectory);

            Assembly.LoadFrom(providerPath);
        }

        private static void EnsureSqliteInteropFlattened(string pluginDirectory)
        {
            const string interopName = "SQLite.Interop.dll";
            var rootInterop = Path.Combine(pluginDirectory, interopName);
            if (File.Exists(rootInterop))
            {
                return; // already present at root — nothing to do
            }

            // Try the architecture-specific sub-folder that the NuGet package creates.
            var archFolder = Environment.Is64BitProcess ? "x64" : "x86";
            var subInterop = Path.Combine(pluginDirectory, archFolder, interopName);
            if (!File.Exists(subInterop))
            {
                // Also try the other arch folder as a fallback.
                var otherArch = Environment.Is64BitProcess ? "x86" : "x64";
                subInterop = Path.Combine(pluginDirectory, otherArch, interopName);
                if (!File.Exists(subInterop))
                {
                    return; // not found anywhere — let SQLite surface a clear error
                }
            }

            try
            {
                File.Copy(subInterop, rootInterop, overwrite: false);
            }
            catch (Exception)
            {
                // If the copy fails (e.g. read-only install dir) continue anyway;
                // the x64\ sub-folder may still work in some hosting configurations.
            }
        }

        private static void ShowStartupError(Exception exception)
        {
            Loc.EnsureInitialized();
            MessageBox.Show(
                Loc.Text(
                    "BIM Issue Manager could not open the issue database.",
                    "BIM Issue Manager ไม่สามารถเปิดฐานข้อมูลปัญหาได้")
                    + Environment.NewLine
                    + exception,
                Loc.Get("Common.AppTitle"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}

