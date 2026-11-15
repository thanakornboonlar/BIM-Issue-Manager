using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("BIM Issue Manager Setup")]
[assembly: AssemblyProduct("BIM Issue Manager")]
[assembly: AssemblyCompany("BIM Issue Manager")]
[assembly: AssemblyDescription("Installer for the BIM Issue Manager Navisworks add-in")]

namespace BIMIssueManagerSetup
{
    internal sealed class SetupOptions
    {
        public string TargetPath;
        public string InstallPath;
        public string ExtractPath;
        public bool Silent;
        public bool Uninstall;
        public bool NoRegistry;
        public bool Force;
        public bool RemoveData;
        public bool Elevated;
        public bool FromTemp;
    }

    internal static class Program
    {
        internal const string ProductName = "BIM Issue Manager for Navisworks";
        internal const string PlugInFolderName = "BIMIssueManager.AddIn";
        internal const string UninstallKeyName = "BIMIssueManager.AddIn";
        internal const string UninstallerFileName = "BIMIssueManagerUninstall.exe";

        [STAThread]
        private static int Main(string[] args)
        {
            var options = Parse(args);
            try
            {
                if (!string.IsNullOrEmpty(options.ExtractPath))
                {
                    Payload.ExtractTo(options.ExtractPath);
                    Console.WriteLine("Payload extracted to " + options.ExtractPath);
                    return 0;
                }

                if (options.Silent)
                {
                    if (options.Uninstall)
                    {
                        InstallerEngine.Uninstall(options, LogToConsole);
                    }
                    else
                    {
                        InstallerEngine.Install(options, LogToConsole);
                    }

                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new SetupForm(options));
                return 0;
            }
            catch (Exception exception)
            {
                LogToConsole(exception.ToString());
                if (!options.Silent)
                {
                    MessageBox.Show(
                        exception.Message,
                        "BIM Issue Manager Setup",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }

                return 1;
            }
        }

        private static void LogToConsole(string message)
        {
            Console.WriteLine(message);
            try
            {
                File.AppendAllText(
                    Path.Combine(
                        Path.GetTempPath(),
                        "BIMIssueManagerSetup.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture)
                        + message
                        + Environment.NewLine);
            }
            catch (Exception exception)
            {
                if (!(exception is IOException)
                    && !(exception is UnauthorizedAccessException))
                {
                    throw;
                }
            }
        }

        private static SetupOptions Parse(string[] args)
        {
            var options = new SetupOptions();
            foreach (var argument in args ?? new string[0])
            {
                var value = argument ?? string.Empty;
                if (value.StartsWith("--target=", StringComparison.OrdinalIgnoreCase))
                {
                    options.TargetPath = value.Substring("--target=".Length).Trim('"');
                }
                else if (value.StartsWith("--extract=", StringComparison.OrdinalIgnoreCase))
                {
                    options.ExtractPath = value.Substring("--extract=".Length).Trim('"');
                }
                else if (value.StartsWith("--install-path=", StringComparison.OrdinalIgnoreCase))
                {
                    options.InstallPath = value.Substring("--install-path=".Length).Trim('"');
                }
                else if (string.Equals(value, "--silent", StringComparison.OrdinalIgnoreCase))
                {
                    options.Silent = true;
                }
                else if (string.Equals(value, "--uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    options.Uninstall = true;
                    options.Silent = true;
                }
                else if (string.Equals(value, "--no-registry", StringComparison.OrdinalIgnoreCase))
                {
                    options.NoRegistry = true;
                }
                else if (string.Equals(value, "--force", StringComparison.OrdinalIgnoreCase))
                {
                    options.Force = true;
                }
                else if (string.Equals(value, "--remove-data", StringComparison.OrdinalIgnoreCase))
                {
                    options.RemoveData = true;
                }
                else if (string.Equals(value, "--elevated", StringComparison.OrdinalIgnoreCase))
                {
                    options.Elevated = true;
                }
                else if (string.Equals(value, "--from-temp", StringComparison.OrdinalIgnoreCase))
                {
                    options.FromTemp = true;
                }
            }

            return options;
        }
    }

    internal static class Payload
    {
        internal static void ExtractTo(string directory)
        {
            Directory.CreateDirectory(directory);
            using (var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("payload.zip"))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        "The installer payload is missing.");
                }

                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            continue;
                        }

                        var target = Path.Combine(
                            directory,
                            entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        var parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        entry.ExtractToFile(target, true);
                    }
                }
            }
        }
    }

    internal static class NavisworksLocator
    {
        internal static string Detect()
        {
            var fromRegistry = DetectFromRegistryKeys();
            if (!string.IsNullOrEmpty(fromRegistry))
            {
                return fromRegistry.TrimEnd('\\');
            }

            const string fallback = @"C:\Program Files\Autodesk\Navisworks Manage 2027";
            return Directory.Exists(fallback) ? fallback : null;
        }

        internal static bool IsValidTarget(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return false;
            }

            return File.Exists(Path.Combine(path, "Autodesk.Navisworks.Api.dll"))
                || Directory.Exists(Path.Combine(path, "Plugins"));
        }

        internal static string GetPlugInRoot(string targetPath)
        {
            return Path.Combine(targetPath, "Plugins");
        }

        internal static string GetInstallPath(string targetPath)
        {
            return Path.Combine(
                GetPlugInRoot(targetPath),
                Program.PlugInFolderName);
        }

        private static string DetectFromRegistryKeys()
        {
            try
            {
                using (var autodesk = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Autodesk\Navisworks Manage"))
                {
                    if (autodesk == null)
                    {
                        return null;
                    }

                    var candidates = new List<KeyValuePair<Version, string>>();
                    foreach (var name in autodesk.GetSubKeyNames())
                    {
                        Version version;
                        if (!Version.TryParse(name, out version))
                        {
                            continue;
                        }

                        using (var location = autodesk.OpenSubKey(name + @"\Location"))
                        {
                            if (location == null)
                            {
                                continue;
                            }

                            var path = location.GetValue("Path") as string;
                            if (!string.IsNullOrWhiteSpace(path)
                                && Directory.Exists(path))
                            {
                                candidates.Add(
                                    new KeyValuePair<Version, string>(version, path));
                            }
                        }
                    }

                    if (candidates.Count == 0)
                    {
                        return null;
                    }

                    return candidates
                        .OrderByDescending(candidate => candidate.Key)
                        .First()
                        .Value;
                }
            }
            catch (Exception exception)
            {
                if (exception is System.Security.SecurityException
                    || exception is UnauthorizedAccessException
                    || exception is IOException)
                {
                    return null;
                }

                throw;
            }
        }
    }

    internal static class InstallerEngine
    {
        internal static bool Install(SetupOptions options, Action<string> log)
        {
            var target = ResolveTarget(options, log);
            if (target == null)
            {
                throw new InvalidOperationException(
                    "The Navisworks folder could not be determined. "
                        + "Choose the Navisworks Manage 2027 folder and try again.");
            }

            if (!NavisworksLocator.IsValidTarget(target))
            {
                throw new InvalidOperationException(
                    "The selected folder does not look like a Navisworks installation: "
                        + target);
            }

            EnsureNavisworksClosed(options, log);

            if (RequiresElevation(options) && !IsAdministrator() && !options.Elevated)
            {
                Elevate(options);
                return false;
            }

            var installPath = NavisworksLocator.GetInstallPath(target);
            var plugInRoot = NavisworksLocator.GetPlugInRoot(target);
            Directory.CreateDirectory(plugInRoot);
            log("Installing to " + installPath);

            string backupPath = null;
            if (Directory.Exists(installPath))
            {
                backupPath = installPath
                    + ".backup-"
                    + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                log("Existing installation found. Backing up to " + backupPath);
                Directory.Move(installPath, backupPath);
            }

            var staging = Path.Combine(
                Path.GetTempPath(),
                "BIMIssueManagerSetup-" + Guid.NewGuid().ToString("N"));
            try
            {
                Payload.ExtractTo(staging);
                CopyDirectory(staging, installPath);
                var uninstaller = Path.Combine(
                    installPath,
                    Program.UninstallerFileName);
                File.Copy(
                    Assembly.GetExecutingAssembly().Location,
                    uninstaller,
                    true);

                if (!options.NoRegistry)
                {
                    RegisterUninstall(installPath, uninstaller, log);
                }

                if (backupPath != null)
                {
                    try
                    {
                        Directory.Delete(backupPath, true);
                    }
                    catch (Exception exception)
                    {
                        if (exception is IOException
                            || exception is UnauthorizedAccessException)
                        {
                            log("Note: the previous version backup was kept at "
                                + backupPath);
                        }
                        else
                        {
                            throw;
                        }
                    }
                }

                log("Installation completed. Start Navisworks Manage 2027 to use the add-in.");
                return true;
            }
            catch
            {
                log("Installation failed. Restoring the previous state.");
                try
                {
                    if (Directory.Exists(installPath))
                    {
                        Directory.Delete(installPath, true);
                    }

                    if (backupPath != null && Directory.Exists(backupPath))
                    {
                        Directory.Move(backupPath, installPath);
                    }
                }
                catch (Exception restoreException)
                {
                    if (restoreException is IOException
                        || restoreException is UnauthorizedAccessException)
                    {
                        log("Restore failed: " + restoreException.Message);
                    }
                    else
                    {
                        throw;
                    }
                }

                throw;
            }
            finally
            {
                TryDeleteDirectory(staging);
            }
        }

        internal static bool Uninstall(SetupOptions options, Action<string> log)
        {
            var installPath = ResolveInstalledPath(options, log);
            if (installPath == null)
            {
                throw new InvalidOperationException(
                    "BIM Issue Manager is not installed for this Navisworks version.");
            }

            EnsureNavisworksClosed(options, log);
            EnsureSafeToRemove(installPath);
            options.InstallPath = installPath;

            if (!options.NoRegistry && !IsAdministrator() && !options.Elevated)
            {
                Elevate(options);
                return false;
            }

            if (!options.FromTemp
                && string.Equals(
                    Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                    installPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                RelaunchFromTemp(options, log);
                return false;
            }

            log("Removing " + installPath);
            if (Directory.Exists(installPath))
            {
                Directory.Delete(installPath, true);
            }

            if (!options.NoRegistry)
            {
                Registry.LocalMachine.DeleteSubKeyTree(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\"
                        + Program.UninstallKeyName,
                    false);
            }

            if (options.RemoveData)
            {
                var dataPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BIMIssueManager");
                log("Removing local issue data at " + dataPath);
                TryDeleteDirectory(dataPath);
            }
            else
            {
                log("Local issue databases were kept in %LOCALAPPDATA%\\BIMIssueManager.");
            }

            log("Uninstall completed.");
            return true;
        }

        private static string ResolveTarget(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.TargetPath))
            {
                return options.TargetPath.TrimEnd('\\');
            }

            var detected = NavisworksLocator.Detect();
            if (!string.IsNullOrEmpty(detected))
            {
                log("Detected Navisworks at " + detected);
            }

            return detected;
        }

        private static string ResolveInstalledPath(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.InstallPath)
                && Directory.Exists(options.InstallPath))
            {
                return options.InstallPath.TrimEnd('\\');
            }

            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\"
                        + Program.UninstallKeyName))
                {
                    if (key != null)
                    {
                        var location = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(location)
                            && Directory.Exists(location))
                        {
                            return location;
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                if (exception is System.Security.SecurityException
                    || exception is UnauthorizedAccessException)
                {
                    log("The uninstall registry entry could not be read.");
                }
                else
                {
                    throw;
                }
            }

            var exePath = Assembly.GetExecutingAssembly().Location;
            var exeDirectory = Path.GetDirectoryName(exePath);
            if (string.Equals(
                    Path.GetFileName(exePath),
                    Program.UninstallerFileName,
                    StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(exeDirectory)
                && File.Exists(Path.Combine(
                    exeDirectory,
                    "BIMIssueManager.AddIn.dll")))
            {
                return exeDirectory;
            }

            var target = !string.IsNullOrWhiteSpace(options.TargetPath)
                ? options.TargetPath.TrimEnd('\\')
                : ResolveTarget(options, log);
            if (target == null)
            {
                return null;
            }

            var installPath = NavisworksLocator.GetInstallPath(target);
            return Directory.Exists(installPath) ? installPath : null;
        }

        private static void EnsureSafeToRemove(string installPath)
        {
            var hasAddIn = File.Exists(
                Path.Combine(installPath, "BIMIssueManager.AddIn.dll"));
            var hasUninstaller = File.Exists(
                Path.Combine(installPath, Program.UninstallerFileName));
            if (!hasAddIn && !hasUninstaller)
            {
                throw new InvalidOperationException(
                    "Refusing to remove this folder because it does not contain "
                        + "a BIM Issue Manager installation: "
                        + installPath);
            }
        }

        private static void RegisterUninstall(
            string installPath,
            string uninstallerPath,
            Action<string> log)
        {
            using (var key = Registry.LocalMachine.CreateSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\"
                    + Program.UninstallKeyName))
            {
                key.SetValue("DisplayName", Program.ProductName + " 2027");
                key.SetValue("DisplayVersion", GetProductVersion());
                key.SetValue("Publisher", "BIM Issue Manager");
                key.SetValue("InstallLocation", installPath);
                key.SetValue("DisplayIcon", uninstallerPath);
                key.SetValue(
                    "UninstallString",
                    "\"" + uninstallerPath + "\" /uninstall");
                key.SetValue(
                    "QuietUninstallString",
                    "\"" + uninstallerPath + "\" /uninstall /silent");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue(
                    "EstimatedSize",
                    (int)Math.Max(1, GetDirectorySize(installPath) / 1024),
                    RegistryValueKind.DWord);
            }

            log("Registered in Apps & Features as \""
                + Program.ProductName
                + " 2027\".");
        }

        private static void RelaunchFromTemp(SetupOptions options, Action<string> log)
        {
            var temporary = Path.Combine(
                Path.GetTempPath(),
                Program.UninstallerFileName);
            File.Copy(
                Assembly.GetExecutingAssembly().Location,
                temporary,
                true);
            log("Restarting the uninstaller from a temporary folder.");
            var arguments = "--uninstall --silent --from-temp"
                + " --install-path=\"" + options.InstallPath + "\""
                + (options.Force ? " --force" : string.Empty)
                + (string.IsNullOrWhiteSpace(options.TargetPath)
                    ? string.Empty
                    : " --target=\"" + options.TargetPath + "\"")
                + (options.NoRegistry ? " --no-registry" : string.Empty)
                + (options.RemoveData ? " --remove-data" : string.Empty);
            var startInfo = new ProcessStartInfo
            {
                FileName = temporary,
                Arguments = arguments,
                UseShellExecute = true
            };
            Process.Start(startInfo);
        }

        private static bool RequiresElevation(SetupOptions options)
        {
            return !options.NoRegistry;
        }

        private static void Elevate(SetupOptions options)
        {
            var arguments = "--elevated"
                + (options.Uninstall ? " --uninstall" : string.Empty)
                + (options.Silent ? " --silent" : string.Empty)
                + (options.Force ? " --force" : string.Empty)
                + (options.NoRegistry ? " --no-registry" : string.Empty)
                + (options.RemoveData ? " --remove-data" : string.Empty)
                + (string.IsNullOrWhiteSpace(options.InstallPath)
                    ? string.Empty
                    : " --install-path=\"" + options.InstallPath + "\"")
                + (string.IsNullOrWhiteSpace(options.TargetPath)
                    ? string.Empty
                    : " --target=\"" + options.TargetPath + "\"");
            var startInfo = new ProcessStartInfo
            {
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(startInfo);
        }

        private static void EnsureNavisworksClosed(
            SetupOptions options,
            Action<string> log)
        {
            var running = Process.GetProcessesByName("Roamer")
                .Concat(Process.GetProcessesByName("Navisworks"))
                .Any();
            if (!running)
            {
                return;
            }

            if (options.Force)
            {
                log("Navisworks is running; continuing because --force was used.");
                return;
            }

            throw new InvalidOperationException(
                "Navisworks is running. Close Navisworks Manage 2027 and run the setup again.");
        }

        private static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static string GetProductVersion()
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version == null ? "1.0.0.0" : version.ToString();
        }

        private static long GetDirectorySize(string path)
        {
            try
            {
                return Directory.GetFiles(path, "*", SearchOption.AllDirectories)
                    .Sum(file => new FileInfo(file).Length);
            }
            catch (Exception exception)
            {
                if (exception is IOException || exception is UnauthorizedAccessException)
                {
                    return 0;
                }

                throw;
            }
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var directory in Directory.GetDirectories(
                source,
                "*",
                SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(
                    Path.Combine(
                        destination,
                        directory.Substring(source.Length).TrimStart('\\')));
            }

            foreach (var file in Directory.GetFiles(
                source,
                "*",
                SearchOption.AllDirectories))
            {
                var target = Path.Combine(
                    destination,
                    file.Substring(source.Length).TrimStart('\\'));
                var parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                File.Copy(file, target, true);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception exception)
            {
                if (!(exception is IOException)
                    && !(exception is UnauthorizedAccessException))
                {
                    throw;
                }
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly SetupOptions _options;
        private readonly TextBox _targetBox;
        private readonly Label _statusLabel;
        private readonly TextBox _logBox;
        private readonly Button _installButton;
        private readonly Button _uninstallButton;
        private readonly Button _closeButton;

        public SetupForm(SetupOptions options)
        {
            _options = options;

            Text = "BIM Issue Manager Setup";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(600, 430);
            BackColor = Color.FromArgb(0xEE, 0xF2, 0xF7);
            Font = new Font("Segoe UI", 9F);

            var header = new Panel
            {
                BackColor = Color.FromArgb(0x0F, 0x6C, 0xBD),
                Dock = DockStyle.Top,
                Height = 66
            };
            header.Controls.Add(new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(18, 10),
                Text = "BIM Issue Manager"
            });
            header.Controls.Add(new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(0xD6, 0xE4, 0xF5),
                Location = new Point(20, 40),
                Text = "Setup for Navisworks Manage 2027 · version " + GetVersion()
            });

            _targetBox = new TextBox
            {
                Left = 18,
                Top = 108,
                Width = 470
            };
            var browseButton = new Button
            {
                Left = 496,
                Top = 106,
                Text = "Browse...",
                Width = 86
            };
            browseButton.Click += (sender, args) => BrowseTarget();
            _statusLabel = new Label
            {
                AutoSize = false,
                Left = 18,
                Top = 136,
                Width = 564,
                Height = 20,
                ForeColor = Color.FromArgb(0x47, 0x55, 0x69),
                Text = string.Empty
            };
            _logBox = new TextBox
            {
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 8.25F),
                Left = 18,
                Top = 166,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Size = new Size(564, 176)
            };

            _installButton = new Button
            {
                BackColor = Color.FromArgb(0x0F, 0x6C, 0xBD),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                Location = new Point(318, 360),
                Size = new Size(84, 34),
                Text = "Install"
            };
            _installButton.FlatAppearance.BorderSize = 0;
            _installButton.Click += (sender, args) => RunInstall();

            _uninstallButton = new Button
            {
                BackColor = Color.FromArgb(0xEE, 0xF2, 0xF7),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(0xB4, 0x23, 0x18),
                Location = new Point(410, 360),
                Size = new Size(94, 34),
                Text = "Uninstall"
            };
            _uninstallButton.FlatAppearance.BorderColor = Color.FromArgb(0xCB, 0xD5, 0xE1);
            _uninstallButton.Click += (sender, args) => RunUninstall();

            _closeButton = new Button
            {
                BackColor = Color.FromArgb(0xEE, 0xF2, 0xF7),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(512, 360),
                Size = new Size(70, 34),
                Text = "Close"
            };
            _closeButton.FlatAppearance.BorderColor = Color.FromArgb(0xCB, 0xD5, 0xE1);
            _closeButton.Click += (sender, args) => Close();

            Controls.Add(new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(18, 84),
                Text = "Navisworks Manage 2027 folder"
            });
            Controls.Add(header);
            Controls.Add(_targetBox);
            Controls.Add(browseButton);
            Controls.Add(_statusLabel);
            Controls.Add(_logBox);
            Controls.Add(_installButton);
            Controls.Add(_uninstallButton);
            Controls.Add(_closeButton);

            var detected = !string.IsNullOrWhiteSpace(options.TargetPath)
                ? options.TargetPath
                : NavisworksLocator.Detect();
            _targetBox.Text = detected ?? string.Empty;
            UpdateStatus();

            if (options.Elevated)
            {
                AppendLog("Running with administrator rights.");
            }
        }

        private static string GetVersion()
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version == null ? "1.0.0.0" : version.ToString();
        }

        private void BrowseTarget()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = "Select the Navisworks Manage 2027 folder",
                ShowNewFolderButton = false
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _targetBox.Text = dialog.SelectedPath;
                    UpdateStatus();
                }
            }
        }

        private void UpdateStatus()
        {
            var target = _targetBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(target))
            {
                _statusLabel.ForeColor = Color.FromArgb(0xB4, 0x23, 0x18);
                _statusLabel.Text = "Navisworks Manage 2027 was not detected. "
                    + "Choose the folder that contains Autodesk.Navisworks.Api.dll.";
                return;
            }

            var installPath = NavisworksLocator.GetInstallPath(target);
            if (NavisworksLocator.IsValidTarget(target))
            {
                _statusLabel.ForeColor = Color.FromArgb(0x15, 0x80, 0x3D);
                _statusLabel.Text = Directory.Exists(installPath)
                    ? "Existing installation found - it will be replaced."
                    : "Ready to install.";
            }
            else
            {
                _statusLabel.ForeColor = Color.FromArgb(0xB4, 0x53, 0x09);
                _statusLabel.Text = "This folder does not look like a Navisworks installation.";
            }
        }

        private void RunInstall()
        {
            _options.TargetPath = _targetBox.Text.Trim();
            if (!NavisworksLocator.IsValidTarget(_options.TargetPath))
            {
                MessageBox.Show(
                    this,
                    "Choose the Navisworks Manage 2027 folder first.",
                    "BIM Issue Manager Setup",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            SetBusy(true);
            AppendLog("Installing...");
            try
            {
                var completed = InstallerEngine.Install(_options, AppendLog);
                if (!completed)
                {
                    AppendLog("Continuing with administrator rights in a new window.");
                    MessageBox.Show(
                        this,
                        "Windows will ask for administrator rights to finish the installation.",
                        "BIM Issue Manager Setup",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    Close();
                    return;
                }

                AppendLog("Done.");
                UpdateStatus();
                MessageBox.Show(
                    this,
                    "BIM Issue Manager was installed. Start Navisworks Manage 2027 "
                        + "to use the add-in.",
                    "BIM Issue Manager Setup",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                Close();
            }
            catch (Exception exception)
            {
                AppendLog("ERROR: " + exception.Message);
                MessageBox.Show(
                    this,
                    exception.Message,
                    "Installation failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void RunUninstall()
        {
            var confirmation = MessageBox.Show(
                this,
                "Remove BIM Issue Manager from Navisworks Manage 2027? "
                    + "Issue databases in %LOCALAPPDATA% are kept.",
                "Uninstall BIM Issue Manager",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            _options.TargetPath = _targetBox.Text.Trim();
            SetBusy(true);
            AppendLog("Uninstalling...");
            try
            {
                var completed = InstallerEngine.Uninstall(_options, AppendLog);
                if (!completed)
                {
                    AppendLog("Continuing with administrator rights in a new window.");
                    Close();
                    return;
                }

                AppendLog("Done.");
                UpdateStatus();
            }
            catch (Exception exception)
            {
                AppendLog("ERROR: " + exception.Message);
                MessageBox.Show(
                    this,
                    exception.Message,
                    "Uninstall failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            _installButton.Enabled = !busy;
            _uninstallButton.Enabled = !busy;
            _closeButton.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            Application.DoEvents();
        }

        private void AppendLog(string message)
        {
            var line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                + "  "
                + message;
            _logBox.AppendText(line + Environment.NewLine);
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
            try
            {
                File.AppendAllText(
                    Path.Combine(
                        Path.GetTempPath(),
                        "BIMIssueManagerSetup.log"),
                    line + Environment.NewLine);
            }
            catch (Exception exception)
            {
                if (!(exception is IOException)
                    && !(exception is UnauthorizedAccessException))
                {
                    throw;
                }
            }

            Application.DoEvents();
        }
    }
}
