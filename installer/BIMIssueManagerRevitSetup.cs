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

[assembly: AssemblyTitle("BIM Issue Manager for Revit Setup")]
[assembly: AssemblyProduct("BIM Issue Manager for Revit")]
[assembly: AssemblyCompany("BIM Issue Manager")]
[assembly: AssemblyDescription("Installer for the BIM Issue Manager Autodesk Revit add-in (2025-2027)")]

namespace BIMIssueManagerRevitSetup
{
    internal sealed class SetupOptions
    {
        public string TargetPath;
        public string InstallPath;
        public string ExtractPath;
        public string Year;
        public bool PerUser;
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
        internal const string ProductName = "BIM Issue Manager for Revit";
        internal const string AddInFolderName = "BIMIssueManager";
        internal const string AddInManifestFileName = "BIMIssueManager.Revit.addin";
        internal const string MainDllFileName = "BIMIssueManager.Revit.dll";
        internal const string UninstallKeyName = "BIMIssueManager.Revit";
        internal const string UninstallerFileName = "BIMIssueManagerRevitUninstall.exe";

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
                        "BIM Issue Manager for Revit Setup",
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
                        "BIMIssueManagerRevitSetup.log"),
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
                else if (value.StartsWith("--year=", StringComparison.OrdinalIgnoreCase))
                {
                    options.Year = value.Substring("--year=".Length).Trim('"');
                }
                else if (string.Equals(value, "--per-user", StringComparison.OrdinalIgnoreCase))
                {
                    options.PerUser = true;
                }
                else if (string.Equals(value, "--silent", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "/silent", StringComparison.OrdinalIgnoreCase))
                {
                    options.Silent = true;
                }
                else if (string.Equals(value, "--uninstall", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value, "/uninstall", StringComparison.OrdinalIgnoreCase))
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
                        "The Revit installer payload is missing.");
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

    internal static class RevitLocator
    {
        internal static readonly string[] SupportedYears = new[] { "2027", "2026", "2025" };

        internal static bool IsYearInstalled(string year)
        {
            if (string.IsNullOrWhiteSpace(year))
            {
                return false;
            }

            var programFilesExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Autodesk",
                "Revit " + year,
                "Revit.exe");
            if (File.Exists(programFilesExe))
            {
                return true;
            }

            var machineAddins = GetAddinsFolder(year, false);
            if (Directory.Exists(machineAddins))
            {
                return true;
            }

            var userAddins = GetAddinsFolder(year, true);
            return Directory.Exists(userAddins);
        }

        internal static string DetectBestYear()
        {
            foreach (var year in SupportedYears)
            {
                if (IsYearInstalled(year))
                {
                    return year;
                }
            }

            return "2026";
        }

        internal static string GetAddinsFolder(string year, bool perUser)
        {
            var resolvedYear = string.IsNullOrWhiteSpace(year) ? DetectBestYear() : year.Trim();
            var baseFolder = Environment.GetFolderPath(
                perUser
                    ? Environment.SpecialFolder.ApplicationData
                    : Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(
                baseFolder,
                "Autodesk",
                "Revit",
                "Addins",
                resolvedYear);
        }

        internal static string NormalizeTargetPath(string path, bool perUser)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            var trimmed = path.Trim().TrimEnd('\\', '/');
            var folderName = Path.GetFileName(trimmed) ?? string.Empty;

            // If user picked C:\Program Files\Autodesk\Revit 2026, map to the Autodesk Addins folder.
            foreach (var year in SupportedYears)
            {
                if (string.Equals(folderName, "Revit " + year, StringComparison.OrdinalIgnoreCase)
                    || File.Exists(Path.Combine(trimmed, "Revit.exe")))
                {
                    var inferredYear = year;
                    if (!string.Equals(folderName, "Revit " + year, StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var candidate in SupportedYears)
                        {
                            if (folderName.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                inferredYear = candidate;
                                break;
                            }
                        }
                    }

                    return GetAddinsFolder(inferredYear, perUser);
                }
            }

            if (string.Equals(folderName, "Addins", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(trimmed, DetectBestYear());
            }

            return trimmed;
        }

        internal static bool IsValidTarget(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var trimmed = path.Trim();
            if (!Path.IsPathRooted(trimmed))
            {
                return false;
            }

            // Never drop .addin directly into Program Files\Autodesk\Revit YYYY.
            if (File.Exists(Path.Combine(trimmed, "Revit.exe")))
            {
                return false;
            }

            return true;
        }

        internal static string GetInstallFolder(string addinsYearRoot)
        {
            return Path.Combine(addinsYearRoot, Program.AddInFolderName);
        }

        internal static string GetManifestPath(string addinsYearRoot)
        {
            return Path.Combine(addinsYearRoot, Program.AddInManifestFileName);
        }

        internal static bool IsProgramDataPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return (!string.IsNullOrWhiteSpace(programData)
                    && path.StartsWith(programData, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(programFiles)
                    && path.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase));
        }
    }

    internal static class InstallerEngine
    {
        internal static bool Install(SetupOptions options, Action<string> log)
        {
            var addinsRoot = ResolveTarget(options, log);
            if (string.IsNullOrWhiteSpace(addinsRoot) || !RevitLocator.IsValidTarget(addinsRoot))
            {
                throw new InvalidOperationException(
                    "Invalid Revit Addins target folder: "
                        + (addinsRoot ?? string.Empty)
                        + ". Select a folder such as C:\\ProgramData\\Autodesk\\Revit\\Addins\\2026.");
            }

            EnsureRevitClosed(options, log);

            if (RequiresElevationForInstall(options, addinsRoot) && !IsAdministrator() && !options.Elevated)
            {
                options.TargetPath = addinsRoot;
                options.Uninstall = false;
                Elevate(options, log);
                return true;
            }

            Directory.CreateDirectory(addinsRoot);
            var installFolder = RevitLocator.GetInstallFolder(addinsRoot);
            var manifestPath = RevitLocator.GetManifestPath(addinsRoot);

            log("Installing Revit add-in into " + installFolder);
            log("Writing add-in manifest to " + manifestPath);

            string backupFolder = null;
            string backupManifest = null;
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

            if (Directory.Exists(installFolder))
            {
                backupFolder = installFolder + ".backup-" + stamp;
                log("Backing up existing folder to " + backupFolder);
                Directory.Move(installFolder, backupFolder);
            }

            if (File.Exists(manifestPath))
            {
                backupManifest = manifestPath + ".backup-" + stamp;
                File.Move(manifestPath, backupManifest);
            }

            var staging = Path.Combine(
                Path.GetTempPath(),
                "BIMIssueManagerRevitSetup-" + Guid.NewGuid().ToString("N"));
            try
            {
                Payload.ExtractTo(staging);
                Directory.CreateDirectory(installFolder);

                var stagedManifest = Path.Combine(staging, Program.AddInManifestFileName);
                foreach (var directory in Directory.GetDirectories(staging, "*", SearchOption.AllDirectories))
                {
                    Directory.CreateDirectory(
                        Path.Combine(installFolder, directory.Substring(staging.Length).TrimStart('\\')));
                }

                foreach (var file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories))
                {
                    if (string.Equals(file, stagedManifest, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var targetFile = Path.Combine(
                        installFolder,
                        file.Substring(staging.Length).TrimStart('\\'));
                    var parentDir = Path.GetDirectoryName(targetFile);
                    if (!string.IsNullOrEmpty(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }

                    File.Copy(file, targetFile, true);
                }

                if (File.Exists(stagedManifest))
                {
                    File.Copy(stagedManifest, manifestPath, true);
                }
                else
                {
                    File.WriteAllText(manifestPath, BuildDefaultAddInManifestXml());
                }

                var uninstaller = Path.Combine(installFolder, Program.UninstallerFileName);
                File.Copy(Assembly.GetExecutingAssembly().Location, uninstaller, true);

                if (!options.NoRegistry && IsAdministrator())
                {
                    RegisterUninstall(addinsRoot, installFolder, uninstaller, log);
                }

                TryCleanupBackups(backupFolder, backupManifest, log);
                log("Revit add-in installation completed. Start Autodesk Revit to use BIM Issue Manager.");
                return true;
            }
            catch
            {
                log("Installation failed. Restoring previous files...");
                try
                {
                    if (Directory.Exists(installFolder))
                    {
                        Directory.Delete(installFolder, true);
                    }

                    if (File.Exists(manifestPath))
                    {
                        File.Delete(manifestPath);
                    }

                    if (backupFolder != null && Directory.Exists(backupFolder))
                    {
                        Directory.Move(backupFolder, installFolder);
                    }

                    if (backupManifest != null && File.Exists(backupManifest))
                    {
                        File.Move(backupManifest, manifestPath);
                    }
                }
                catch (Exception restoreEx)
                {
                    if (restoreEx is IOException || restoreEx is UnauthorizedAccessException)
                    {
                        log("Restore warning: " + restoreEx.Message);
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
            var installFolder = ResolveInstalledFolder(options, log);
            if (installFolder == null)
            {
                throw new InvalidOperationException(
                    "BIM Issue Manager for Revit does not appear to be installed at this location.");
            }

            EnsureRevitClosed(options, log);
            EnsureSafeToRemove(installFolder);
            options.InstallPath = installFolder;

            var parentDir = Path.GetDirectoryName(installFolder);
            var manifestPath = string.IsNullOrWhiteSpace(parentDir)
                ? null
                : Path.Combine(parentDir, Program.AddInManifestFileName);

            if (options.PerUser && !RevitLocator.IsProgramDataPath(installFolder) && !IsAdministrator())
            {
                options.NoRegistry = true;
            }

            var needsElevation = (!options.NoRegistry || RevitLocator.IsProgramDataPath(installFolder));
            if (needsElevation && !IsAdministrator() && !options.Elevated)
            {
                options.Uninstall = true;
                Elevate(options, log);
                return true;
            }

            if (!options.FromTemp
                && string.Equals(
                    Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                    installFolder,
                    StringComparison.OrdinalIgnoreCase))
            {
                RelaunchFromTemp(options, log);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(manifestPath) && File.Exists(manifestPath))
            {
                log("Removing manifest " + manifestPath);
                File.Delete(manifestPath);
            }

            log("Removing add-in folder " + installFolder);
            if (!options.NoRegistry && IsAdministrator())
            {
                Registry.LocalMachine.DeleteSubKeyTree(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.UninstallKeyName,
                    false);
            }

            DeleteDirectoryWithRetry(installFolder, log);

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
                log("Local SQLite databases and OneDrive settings were kept in %LOCALAPPDATA%\\BIMIssueManager.");
            }

            log("Revit add-in uninstall completed.");
            return true;
        }

        private static string ResolveTarget(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.TargetPath))
            {
                return RevitLocator.NormalizeTargetPath(options.TargetPath, options.PerUser);
            }

            var year = !string.IsNullOrWhiteSpace(options.Year)
                ? options.Year
                : RevitLocator.DetectBestYear();
            var detected = RevitLocator.GetAddinsFolder(year, options.PerUser);
            log("Target Revit Addins folder: " + detected);
            return detected;
        }

        private static string ResolveInstalledFolder(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.InstallPath)
                && Directory.Exists(options.InstallPath))
            {
                return options.InstallPath.TrimEnd('\\');
            }

            if (!string.IsNullOrWhiteSpace(options.TargetPath))
            {
                var normalized = RevitLocator.NormalizeTargetPath(options.TargetPath, options.PerUser);
                var fromTarget = RevitLocator.GetInstallFolder(normalized);
                if (Directory.Exists(fromTarget))
                {
                    return fromTarget;
                }
            }

            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.UninstallKeyName))
                {
                    if (key != null)
                    {
                        var location = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(location) && Directory.Exists(location))
                        {
                            return location;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
                {
                    log("Uninstall registry entry could not be read.");
                }
                else
                {
                    throw;
                }
            }

            var exePath = Assembly.GetExecutingAssembly().Location;
            var exeDir = Path.GetDirectoryName(exePath);
            if (string.Equals(Path.GetFileName(exePath), Program.UninstallerFileName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(exeDir)
                && File.Exists(Path.Combine(exeDir, Program.MainDllFileName)))
            {
                return exeDir;
            }

            foreach (var year in RevitLocator.SupportedYears)
            {
                var machine = RevitLocator.GetInstallFolder(RevitLocator.GetAddinsFolder(year, false));
                if (Directory.Exists(machine))
                {
                    return machine;
                }

                var user = RevitLocator.GetInstallFolder(RevitLocator.GetAddinsFolder(year, true));
                if (Directory.Exists(user))
                {
                    return user;
                }
            }

            return null;
        }

        private static void EnsureSafeToRemove(string installFolder)
        {
            var hasDll = File.Exists(Path.Combine(installFolder, Program.MainDllFileName));
            var hasUninstaller = File.Exists(Path.Combine(installFolder, Program.UninstallerFileName));
            if (!hasDll && !hasUninstaller)
            {
                throw new InvalidOperationException(
                    "Refusing to remove folder because it does not contain BIM Issue Manager for Revit: " + installFolder);
            }
        }

        private static void RegisterUninstall(
            string addinsRoot,
            string installFolder,
            string uninstallerPath,
            Action<string> log)
        {
            using (var key = Registry.LocalMachine.CreateSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.UninstallKeyName))
            {
                key.SetValue("DisplayName", Program.ProductName);
                key.SetValue("DisplayVersion", GetProductVersion());
                key.SetValue("Publisher", "BIM Issue Manager");
                key.SetValue("InstallLocation", installFolder);
                key.SetValue("AddinsRoot", addinsRoot);
                key.SetValue("DisplayIcon", uninstallerPath);
                key.SetValue("UninstallString", "\"" + uninstallerPath + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" --uninstall --silent");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue(
                    "EstimatedSize",
                    (int)Math.Max(1, GetDirectorySize(installFolder) / 1024),
                    RegistryValueKind.DWord);
            }

            log("Registered in Apps & Features as \"" + Program.ProductName + "\".");
        }

        private static bool RequiresElevationForInstall(SetupOptions options, string addinsRoot)
        {
            if (options.PerUser && !RevitLocator.IsProgramDataPath(addinsRoot) && !IsAdministrator())
            {
                options.NoRegistry = true;
            }

            return RevitLocator.IsProgramDataPath(addinsRoot) || !options.NoRegistry;
        }

        private static void RelaunchFromTemp(SetupOptions options, Action<string> log)
        {
            var temporary = Path.Combine(Path.GetTempPath(), Program.UninstallerFileName);
            File.Copy(Assembly.GetExecutingAssembly().Location, temporary, true);
            log("Restarting the uninstaller from temporary folder.");
            var arguments = "--uninstall --silent --from-temp"
                + " --install-path=\"" + options.InstallPath + "\""
                + (options.Force ? " --force" : string.Empty)
                + (string.IsNullOrWhiteSpace(options.TargetPath) ? string.Empty : " --target=\"" + options.TargetPath + "\"")
                + (options.NoRegistry ? " --no-registry" : string.Empty)
                + (options.RemoveData ? " --remove-data" : string.Empty);
            Process.Start(new ProcessStartInfo
            {
                FileName = temporary,
                Arguments = arguments,
                UseShellExecute = true
            });
        }

        private static void Elevate(SetupOptions options, Action<string> log)
        {
            log("Requesting administrator permission...");
            var arguments = "--elevated --silent"
                + (options.Uninstall ? " --uninstall" : string.Empty)
                + (options.Force ? " --force" : string.Empty)
                + (options.NoRegistry ? " --no-registry" : string.Empty)
                + (options.PerUser ? " --per-user" : string.Empty)
                + (options.RemoveData ? " --remove-data" : string.Empty)
                + (string.IsNullOrWhiteSpace(options.Year) ? string.Empty : " --year=\"" + options.Year + "\"")
                + (string.IsNullOrWhiteSpace(options.InstallPath) ? string.Empty : " --install-path=\"" + options.InstallPath + "\"")
                + (string.IsNullOrWhiteSpace(options.TargetPath) ? string.Empty : " --target=\"" + options.TargetPath + "\"");
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas"
            }))
            {
                if (process == null)
                {
                    throw new InvalidOperationException("Could not start elevated setup process.");
                }

                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        "Elevated setup process failed (exit code " + process.ExitCode + ").");
                }
            }
        }

        private static void EnsureRevitClosed(SetupOptions options, Action<string> log)
        {
            var running = Process.GetProcessesByName("Revit").Any();
            if (!running)
            {
                return;
            }

            if (options.Force)
            {
                log("Autodesk Revit is running; continuing because --force was used.");
                return;
            }

            throw new InvalidOperationException(
                "Autodesk Revit is currently running. Please close Revit and run setup again.");
        }

        private static string BuildDefaultAddInManifestXml()
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n"
                + "<RevitAddIns>\r\n"
                + "  <AddIn Type=\"Application\">\r\n"
                + "    <Name>BIM Issue Manager</Name>\r\n"
                + "    <Assembly>BIMIssueManager\\BIMIssueManager.Revit.dll</Assembly>\r\n"
                + "    <AddInId>E7C4B9A2-31D8-4F62-9A15-8C304E2B7109</AddInId>\r\n"
                + "    <FullClassName>BIMIssueManager.AddIn.Revit.BIMIssueManagerRevitApp</FullClassName>\r\n"
                + "    <VendorId>BIMM</VendorId>\r\n"
                + "    <VendorDescription>BIM Issue Manager (Revit Modeler Resolve &amp; Reply)</VendorDescription>\r\n"
                + "  </AddIn>\r\n"
                + "</RevitAddIns>\r\n";
        }

        private static void TryCleanupBackups(string backupFolder, string backupManifest, Action<string> log)
        {
            if (backupFolder != null)
            {
                try
                {
                    Directory.Delete(backupFolder, true);
                }
                catch (Exception ex)
                {
                    if (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        log("Previous add-in backup kept at " + backupFolder);
                    }
                    else
                    {
                        throw;
                    }
                }
            }

            if (backupManifest != null)
            {
                try
                {
                    File.Delete(backupManifest);
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException) && !(ex is UnauthorizedAccessException))
                    {
                        throw;
                    }
                }
            }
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
            catch (Exception ex)
            {
                if (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return 0;
                }

                throw;
            }
        }

        private static void DeleteDirectoryWithRetry(string path, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            Exception lastError = null;
            for (var attempt = 0; attempt < 25; attempt++)
            {
                try
                {
                    if (!Directory.Exists(path)) return;
                    Directory.Delete(path, true);
                    return;
                }
                catch (UnauthorizedAccessException ex)
                {
                    lastError = ex;
                    System.Threading.Thread.Sleep(200);
                }
                catch (IOException ex)
                {
                    lastError = ex;
                    System.Threading.Thread.Sleep(200);
                }
            }

            log("Warning: Could not completely remove " + path + ": " + (lastError != null ? lastError.Message : "locked"));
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
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException))
                {
                    throw;
                }
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly SetupOptions _options;
        private readonly ComboBox _yearCombo;
        private readonly RadioButton _allUsersRadio;
        private readonly RadioButton _perUserRadio;
        private readonly TextBox _targetBox;
        private readonly Label _statusLabel;
        private readonly TextBox _logBox;
        private readonly Button _installButton;
        private readonly Button _uninstallButton;
        private readonly Button _closeButton;
        private bool _updatingPath;

        public SetupForm(SetupOptions options)
        {
            _options = options;

            Text = "BIM Issue Manager for Revit Setup";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(620, 480);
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
                Text = "BIM Issue Manager for Revit"
            });
            header.Controls.Add(new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(0xD6, 0xE4, 0xF5),
                Location = new Point(20, 40),
                Text = "Resolve, Zoom 3D & OneDrive Sync Add-in (Revit 2025–2027) · version " + GetVersion()
            });

            var yearTitle = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(18, 80),
                Text = "Revit Version & Install Scope"
            };

            _yearCombo = new ComboBox
            {
                Left = 18,
                Top = 102,
                Width = 170,
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            var bestYear = !string.IsNullOrWhiteSpace(options.Year)
                ? options.Year
                : RevitLocator.DetectBestYear();
            var selectIdx = 0;
            for (var i = 0; i < RevitLocator.SupportedYears.Length; i++)
            {
                var y = RevitLocator.SupportedYears[i];
                var installed = RevitLocator.IsYearInstalled(y);
                _yearCombo.Items.Add(installed ? ("Revit " + y + " (Detected)") : ("Revit " + y));
                if (string.Equals(y, bestYear, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = i;
                }
            }

            _yearCombo.SelectedIndex = selectIdx;
            _yearCombo.SelectedIndexChanged += (s, e) => SyncTargetFromControls();

            _allUsersRadio = new RadioButton
            {
                AutoSize = true,
                Left = 204,
                Top = 104,
                Text = "All Users (ProgramData)",
                Checked = !options.PerUser
            };
            _allUsersRadio.CheckedChanged += (s, e) => SyncTargetFromControls();

            _perUserRadio = new RadioButton
            {
                AutoSize = true,
                Left = 382,
                Top = 104,
                Text = "Current User (AppData - No Admin)",
                Checked = options.PerUser
            };
            _perUserRadio.CheckedChanged += (s, e) => SyncTargetFromControls();

            var folderTitle = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(18, 138),
                Text = "Revit Addins Target Folder (.addin & BIMIssueManager\\)"
            };

            _targetBox = new TextBox
            {
                Left = 18,
                Top = 160,
                Width = 490
            };
            _targetBox.TextChanged += (s, e) =>
            {
                if (!_updatingPath)
                {
                    UpdateStatus();
                }
            };

            var browseButton = new Button
            {
                Left = 516,
                Top = 158,
                Text = "Browse...",
                Width = 86
            };
            browseButton.Click += (sender, args) => BrowseTarget();

            _statusLabel = new Label
            {
                AutoSize = false,
                Left = 18,
                Top = 188,
                Width = 584,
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
                Top = 216,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Size = new Size(584, 176)
            };

            _installButton = new Button
            {
                BackColor = Color.FromArgb(0x0F, 0x6C, 0xBD),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                Location = new Point(338, 410),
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
                Location = new Point(430, 410),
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
                Location = new Point(532, 410),
                Size = new Size(70, 34),
                Text = "Close"
            };
            _closeButton.FlatAppearance.BorderColor = Color.FromArgb(0xCB, 0xD5, 0xE1);
            _closeButton.Click += (sender, args) => Close();

            Controls.Add(header);
            Controls.Add(yearTitle);
            Controls.Add(_yearCombo);
            Controls.Add(_allUsersRadio);
            Controls.Add(_perUserRadio);
            Controls.Add(folderTitle);
            Controls.Add(_targetBox);
            Controls.Add(browseButton);
            Controls.Add(_statusLabel);
            Controls.Add(_logBox);
            Controls.Add(_installButton);
            Controls.Add(_uninstallButton);
            Controls.Add(_closeButton);

            if (!string.IsNullOrWhiteSpace(options.TargetPath))
            {
                _updatingPath = true;
                _targetBox.Text = RevitLocator.NormalizeTargetPath(options.TargetPath, options.PerUser);
                _updatingPath = false;
                UpdateStatus();
            }
            else
            {
                SyncTargetFromControls();
            }

            if (options.Elevated)
            {
                AppendLog("Running with administrator rights.");
            }
        }

        private string GetSelectedYear()
        {
            var idx = _yearCombo.SelectedIndex;
            if (idx >= 0 && idx < RevitLocator.SupportedYears.Length)
            {
                return RevitLocator.SupportedYears[idx];
            }

            return "2026";
        }

        private void SyncTargetFromControls()
        {
            _updatingPath = true;
            _targetBox.Text = RevitLocator.GetAddinsFolder(GetSelectedYear(), _perUserRadio.Checked);
            _updatingPath = false;
            UpdateStatus();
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
                Description = "Select Autodesk Revit Addins year folder (e.g. C:\\ProgramData\\Autodesk\\Revit\\Addins\\2026)",
                ShowNewFolderButton = true
            })
            {
                if (Directory.Exists(_targetBox.Text.Trim()))
                {
                    dialog.SelectedPath = _targetBox.Text.Trim();
                }

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _targetBox.Text = RevitLocator.NormalizeTargetPath(dialog.SelectedPath, _perUserRadio.Checked);
                    UpdateStatus();
                }
            }
        }

        private void UpdateStatus()
        {
            var target = RevitLocator.NormalizeTargetPath(_targetBox.Text.Trim(), _perUserRadio.Checked);
            if (!RevitLocator.IsValidTarget(target))
            {
                _statusLabel.ForeColor = Color.FromArgb(0xB4, 0x23, 0x18);
                _statusLabel.Text = "Please choose a valid Revit Addins folder (not Program Files\\Revit YYYY).";
                return;
            }

            var installFolder = RevitLocator.GetInstallFolder(target);
            var manifestPath = RevitLocator.GetManifestPath(target);
            if (Directory.Exists(installFolder) || File.Exists(manifestPath))
            {
                _statusLabel.ForeColor = Color.FromArgb(0x15, 0x80, 0x3D);
                _statusLabel.Text = "Existing Revit add-in found — Install will upgrade files cleanly.";
            }
            else
            {
                _statusLabel.ForeColor = Color.FromArgb(0x15, 0x80, 0x3D);
                _statusLabel.Text = "Ready to install BIM Issue Manager for Revit " + GetSelectedYear() + ".";
            }
        }

        private void RunInstall()
        {
            var normalized = RevitLocator.NormalizeTargetPath(_targetBox.Text.Trim(), _perUserRadio.Checked);
            _targetBox.Text = normalized;
            if (!RevitLocator.IsValidTarget(normalized))
            {
                MessageBox.Show(
                    this,
                    "Please enter or browse a valid Revit Addins folder.",
                    "BIM Issue Manager for Revit Setup",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            _options.TargetPath = normalized;
            _options.Year = GetSelectedYear();
            _options.PerUser = _perUserRadio.Checked;
            if (_perUserRadio.Checked)
            {
                _options.NoRegistry = true;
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
                        "Windows will ask for administrator rights to install into ProgramData.",
                        "BIM Issue Manager for Revit Setup",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    Close();
                    return;
                }

                AppendLog("Done.");
                UpdateStatus();
                MessageBox.Show(
                    this,
                    "BIM Issue Manager for Revit has been installed to:\n" + normalized + "\n\nStart Autodesk Revit to open the BIM Issue Manager tab.",
                    "BIM Issue Manager for Revit Setup",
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
            var normalized = RevitLocator.NormalizeTargetPath(_targetBox.Text.Trim(), _perUserRadio.Checked);
            var confirmation = MessageBox.Show(
                this,
                "Remove BIM Issue Manager for Revit from:\n" + normalized + "\n\nYour local SQLite databases and OneDrive settings in %LOCALAPPDATA% are kept.",
                "Uninstall BIM Issue Manager for Revit",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes)
            {
                return;
            }

            _options.TargetPath = normalized;
            _options.Year = GetSelectedYear();
            _options.PerUser = _perUserRadio.Checked;
            if (_perUserRadio.Checked)
            {
                _options.NoRegistry = true;
            }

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
                MessageBox.Show(
                    this,
                    "BIM Issue Manager for Revit has been uninstalled.",
                    "BIM Issue Manager for Revit Setup",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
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
                    Path.Combine(Path.GetTempPath(), "BIMIssueManagerRevitSetup.log"),
                    line + Environment.NewLine);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException))
                {
                    throw;
                }
            }

            Application.DoEvents();
        }
    }
}
