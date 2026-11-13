
using Autodesk.Navisworks.Api.Plugins;
using System;
using System.Data.Common;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BIMIssueManager.AddIn.Infrastructure.SQLite;
using BIMIssueManager.AddIn.Presentation;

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
    public class BIMIssueManagerPlugin : CommandHandlerPlugin
    {
        private const string OpenIssueManagerCommandId =
            "ID_BIMIssueManager_Open";
        private static IssueManagerForm _issueManagerForm;
        private static string _activeModelKey;

        public override int ExecuteCommand(
            string commandId,
            params string[] parameters)
        {
            if (!string.Equals(
                commandId,
                OpenIssueManagerCommandId,
                StringComparison.Ordinal))
            {
                throw new ArgumentOutOfRangeException(nameof(commandId));
            }

            return OpenIssueManager();
        }

        public override CommandState CanExecuteCommand(string commandId)
        {
            var isOpenIssueManagerCommand = string.Equals(
                commandId,
                OpenIssueManagerCommandId,
                StringComparison.Ordinal);

            if (isOpenIssueManagerCommand)
            {
                EnsureRibbonIcon();
            }

            return new CommandState
            {
                IsEnabled = isOpenIssueManagerCommand,
                IsVisible = isOpenIssueManagerCommand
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

        // The ribbon XAML is parsed before this assembly is loaded, so the icon
        // is applied here once the ribbon items exist.
        private static void EnsureRibbonIcon()
        {
            if (_ribbonIconHooked)
            {
                return;
            }

            _ribbonIconHooked = true;
            try
            {
                Autodesk.Windows.ComponentManager.ItemInitialized +=
                    RibbonItemInitialized;
                ApplyRibbonIcon();

                var dispatcher = Dispatcher.CurrentDispatcher;
                if (dispatcher != null)
                {
                    dispatcher.BeginInvoke(
                        new Action(ApplyRibbonIcon),
                        DispatcherPriority.ApplicationIdle);
                }
            }
            catch (Exception)
            {
                // The ribbon icon is cosmetic; never break the add-in for it.
            }
        }

        private static void RibbonItemInitialized(
            object sender,
            Autodesk.Windows.RibbonItemEventArgs e)
        {
            var button = e.Item as Autodesk.Windows.RibbonButton;
            if (button != null
                && string.Equals(
                    button.Id,
                    OpenIssueManagerCommandId,
                    StringComparison.Ordinal))
            {
                ApplyButtonIcon(button);
            }
        }

        private static void ApplyRibbonIcon()
        {
            try
            {
                var ribbon = Autodesk.Windows.ComponentManager.Ribbon;
                if (ribbon == null)
                {
                    return;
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

                        foreach (Autodesk.Windows.RibbonItem item in source.Items)
                        {
                            var button = item as Autodesk.Windows.RibbonButton;
                            if (button != null
                                && string.Equals(
                                    button.Id,
                                    OpenIssueManagerCommandId,
                                    StringComparison.Ordinal))
                            {
                                ApplyButtonIcon(button);
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // The ribbon icon is cosmetic; never break the add-in for it.
            }
        }

        private static void ApplyButtonIcon(Autodesk.Windows.RibbonButton button)
        {
            try
            {
                var small = LoadRibbonImage("RibbonLogo16.png");
                var large = LoadRibbonImage("RibbonLogo32.png");
                if (small != null)
                {
                    button.Image = small;
                }

                if (large != null)
                {
                    button.LargeImage = large;
                }

                button.ShowImage = true;
            }
            catch (Exception)
            {
                // The ribbon icon is cosmetic; never break the add-in for it.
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
            var document =
                Autodesk.Navisworks.Api.Application.ActiveDocument;

            if (document == null)
            {
                MessageBox.Show(
                    "Please open a Navisworks document first."
                );
                return 0;
            }

            var modelKey = document.FileName;
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                MessageBox.Show(
                    "Please save the Navisworks document before using BIM Issue Manager.",
                    "BIM Issue Manager"
                );
                return 0;
            }

            if (_issueManagerForm != null && !_issueManagerForm.IsDisposed)
            {
                if (string.Equals(_activeModelKey, modelKey, StringComparison.OrdinalIgnoreCase))
                {
                    _issueManagerForm.RefreshIssues();
                    _issueManagerForm.Activate();
                    return 0;
                }

                _issueManagerForm.Close();
                _issueManagerForm = null;
            }

            try
            {
                var database = CreateIssueDatabase(modelKey);
                var modelName = string.IsNullOrWhiteSpace(document.Title)
                    ? modelKey
                    : document.Title;
                var form = new IssueManagerForm(database, modelName, modelKey);

                _issueManagerForm = form;
                _activeModelKey = modelKey;
                Autodesk.Navisworks.Api.Application.ActiveDocumentChanged +=
                    ActiveDocumentChanged;
                form.FormClosed += (sender, args) =>
                {
                    Autodesk.Navisworks.Api.Application.ActiveDocumentChanged -=
                        ActiveDocumentChanged;

                    if (ReferenceEquals(_issueManagerForm, form))
                    {
                        _issueManagerForm = null;
                        _activeModelKey = null;
                    }
                };
                form.Show();
            }
            catch (DbException exception)
            {
                ShowStartupError(exception);
            }
            catch (UnauthorizedAccessException exception)
            {
                ShowStartupError(exception);
            }
            catch (BadImageFormatException exception)
            {
                ShowStartupError(exception);
            }
            catch (FileLoadException exception)
            {
                ShowStartupError(exception);
            }
            catch (IOException exception)
            {
                ShowStartupError(exception);
            }
            catch (InvalidOperationException exception)
            {
                ShowStartupError(exception);
            }

            return 0;
        }

        internal static IssueDatabase CreateIssueDatabase(string modelKey)
        {
            LoadSqliteProvider();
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

            Assembly.LoadFrom(providerPath);
        }

        private static void ActiveDocumentChanged(object sender, EventArgs e)
        {
            if (_issueManagerForm != null && !_issueManagerForm.IsDisposed)
            {
                _issueManagerForm.Close();
            }
        }

        private static void ShowStartupError(Exception exception)
        {
            MessageBox.Show(
                "BIM Issue Manager could not open the issue database."
                    + Environment.NewLine
                    + exception,
                "BIM Issue Manager",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}

