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
[assembly: AssemblyDescription("Unified installer for BIM Issue Manager (Navisworks Manage 2027 & Autodesk Revit 2025-2027)")]

namespace BIMIssueManagerSetup
{
    internal sealed class SetupOptions
    {
        public string TargetPath;
        public string InstallPath;
        public string ExtractPath;
        public string RevitTargetPath;
        public string RevitInstallPath;
        public string RevitYear;
        public bool InstallNavisworks = true;
        public bool InstallRevit;
        public bool RevitExplicit;
        public bool RevitPerUser;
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
        internal const string RevitProductName = "BIM Issue Manager for Revit";
        internal const string PlugInFolderName = "BIMIssueManager.AddIn";
        internal const string RevitFolderName = "BIMIssueManager";
        internal const string RevitManifestFileName = "BIMIssueManager.Revit.addin";
        internal const string RevitMainDllFileName = "BIMIssueManager.Revit.dll";
        internal const string UninstallKeyName = "BIMIssueManager.AddIn";
        internal const string RevitUninstallKeyName = "BIMIssueManager.Revit";
        internal const string UninstallerFileName = "BIMIssueManagerUninstall.exe";
        internal const string RevitUninstallerFileName = "BIMIssueManagerRevitUninstall.exe";

        [STAThread]
        private static int Main(string[] args)
        {
            var options = Parse(args);
            try
            {
                if (!string.IsNullOrEmpty(options.ExtractPath))
                {
                    Payload.ExtractResourceTo("payload.zip", Path.Combine(options.ExtractPath, "Navisworks"));
                    if (Payload.HasResource("revit-payload.zip"))
                    {
                        Payload.ExtractResourceTo("revit-payload.zip", Path.Combine(options.ExtractPath, "Revit"));
                    }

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
                    Path.Combine(Path.GetTempPath(), "BIMIssueManagerSetup.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture)
                        + message
                        + Environment.NewLine);
            }
            catch (Exception exception)
            {
                if (!(exception is IOException) && !(exception is UnauthorizedAccessException))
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
                else if (value.StartsWith("--revit-target=", StringComparison.OrdinalIgnoreCase))
                {
                    options.RevitTargetPath = value.Substring("--revit-target=".Length).Trim('"');
                    options.InstallRevit = true;
                    options.RevitExplicit = true;
                }
                else if (value.StartsWith("--revit-install-path=", StringComparison.OrdinalIgnoreCase))
                {
                    options.RevitInstallPath = value.Substring("--revit-install-path=".Length).Trim('"');
                    options.InstallRevit = true;
                    options.RevitExplicit = true;
                }
                else if (value.StartsWith("--revit-year=", StringComparison.OrdinalIgnoreCase))
                {
                    options.RevitYear = value.Substring("--revit-year=".Length).Trim('"');
                    options.InstallRevit = true;
                    options.RevitExplicit = true;
                }
                else if (string.Equals(value, "--with-revit", StringComparison.OrdinalIgnoreCase))
                {
                    options.InstallRevit = true;
                    options.RevitExplicit = true;
                }
                else if (string.Equals(value, "--no-revit", StringComparison.OrdinalIgnoreCase))
                {
                    options.InstallRevit = false;
                    options.RevitExplicit = true;
                }
                else if (string.Equals(value, "--no-navisworks", StringComparison.OrdinalIgnoreCase))
                {
                    options.InstallNavisworks = false;
                }
                else if (string.Equals(value, "--revit-only", StringComparison.OrdinalIgnoreCase))
                {
                    options.InstallNavisworks = false;
                    options.InstallRevit = true;
                    options.RevitExplicit = true;
                }
                else if (string.Equals(value, "--revit-per-user", StringComparison.OrdinalIgnoreCase))
                {
                    options.RevitPerUser = true;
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
        internal static bool HasResource(string resourceName)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceInfo(resourceName) != null;
        }

        internal static void ExtractTo(string directory)
        {
            ExtractResourceTo("payload.zip", directory);
        }

        internal static void ExtractResourceTo(string resourceName, string directory)
        {
            Directory.CreateDirectory(directory);
            using (var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        "The installer payload '" + resourceName + "' is missing.");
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
            return Path.Combine(GetPlugInRoot(targetPath), Program.PlugInFolderName);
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
                            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                            {
                                candidates.Add(new KeyValuePair<Version, string>(version, path));
                            }
                        }
                    }

                    if (candidates.Count == 0)
                    {
                        return null;
                    }

                    return candidates.OrderByDescending(candidate => candidate.Key).First().Value;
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

            if (Directory.Exists(GetAddinsFolder(year, false)))
            {
                return true;
            }

            return Directory.Exists(GetAddinsFolder(year, true));
        }

        internal static bool HasAnyRevitInstalled()
        {
            foreach (var year in SupportedYears)
            {
                var exe = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "Autodesk",
                    "Revit " + year,
                    "Revit.exe");
                if (File.Exists(exe))
                {
                    return true;
                }
            }

            return false;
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

        internal static string ExtractYearFromAddinsRoot(string addinsRoot)
        {
            if (string.IsNullOrWhiteSpace(addinsRoot))
            {
                return null;
            }

            var trimmed = addinsRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parts = trimmed.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = parts.Length - 1; i >= 0; i--)
            {
                foreach (var y in SupportedYears)
                {
                    if (string.Equals(parts[i], y, StringComparison.OrdinalIgnoreCase))
                    {
                        return y;
                    }
                }
            }

            return null;
        }

        internal static int DetectHostDotNetMajor(string addinsRoot)
        {
            var year = ExtractYearFromAddinsRoot(addinsRoot);
            if (!string.IsNullOrEmpty(year))
            {
                var revitDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "Autodesk",
                    "Revit " + year);
                foreach (var cfgName in new[] { "AddInManager.runtimeconfig.json", "UIFrameworkServices.runtimeconfig.json" })
                {
                    var cfgPath = Path.Combine(revitDir, cfgName);
                    if (File.Exists(cfgPath))
                    {
                        try
                        {
                            var text = File.ReadAllText(cfgPath);
                            if (text.IndexOf("\"net10.0\"", StringComparison.OrdinalIgnoreCase) >= 0) return 10;
                            if (text.IndexOf("\"net8.0\"", StringComparison.OrdinalIgnoreCase) >= 0) return 8;
                        }
                        catch
                        {
                        }
                    }
                }

                return string.Equals(year, "2025", StringComparison.OrdinalIgnoreCase) ? 8 : 10;
            }

            return 10;
        }

        internal static string GetAddinsFolder(string year, bool perUser)
        {
            var resolvedYear = string.IsNullOrWhiteSpace(year) ? DetectBestYear() : year.Trim();
            var baseFolder = Environment.GetFolderPath(
                perUser
                    ? Environment.SpecialFolder.ApplicationData
                    : Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(baseFolder, "Autodesk", "Revit", "Addins", resolvedYear);
        }

        internal static string NormalizeTargetPath(string path, bool perUser)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            var trimmed = path.Trim().TrimEnd('\\', '/');
            var folderName = Path.GetFileName(trimmed) ?? string.Empty;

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

            if (File.Exists(Path.Combine(trimmed, "Revit.exe")))
            {
                return false;
            }

            return true;
        }

        internal static string GetInstallFolder(string addinsYearRoot)
        {
            return Path.Combine(addinsYearRoot, Program.RevitFolderName);
        }

        internal static string GetManifestPath(string addinsYearRoot)
        {
            return Path.Combine(addinsYearRoot, Program.RevitManifestFileName);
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
            if (!options.InstallNavisworks && !options.InstallRevit)
            {
                throw new InvalidOperationException("Select at least one application (Navisworks or Revit) to install.");
            }

            string nwTarget = null;
            if (options.InstallNavisworks)
            {
                nwTarget = ResolveNavisworksTarget(options, log);
                if (nwTarget == null)
                {
                    throw new InvalidOperationException(
                        "The Navisworks folder could not be determined. "
                            + "Choose the Navisworks Manage 2027 folder or uncheck Navisworks.");
                }

                if (!NavisworksLocator.IsValidTarget(nwTarget))
                {
                    throw new InvalidOperationException(
                        "The selected folder does not look like a Navisworks installation: " + nwTarget);
                }

                EnsureNavisworksClosed(options, log);
            }

            string revitRoot = null;
            if (options.InstallRevit)
            {
                if (!Payload.HasResource("revit-payload.zip"))
                {
                    throw new InvalidOperationException("Revit add-in payload is not bundled in this setup.");
                }

                revitRoot = ResolveRevitTarget(options, log);
                if (string.IsNullOrWhiteSpace(revitRoot) || !RevitLocator.IsValidTarget(revitRoot))
                {
                    throw new InvalidOperationException("Invalid Revit Addins target folder: " + (revitRoot ?? string.Empty));
                }

                EnsureRevitClosed(options, log);
            }

            if (RequiresElevationForInstall(options, nwTarget, revitRoot) && !IsAdministrator() && !options.Elevated)
            {
                options.Uninstall = false;
                if (nwTarget != null) options.TargetPath = nwTarget;
                if (revitRoot != null) options.RevitTargetPath = revitRoot;
                Elevate(options, log);
                return true;
            }

            if (options.InstallNavisworks)
            {
                InstallNavisworksInternal(nwTarget, options, log);
            }

            if (options.InstallRevit)
            {
                var installedRevit = InstallRevitInternal(revitRoot, options, log);
                if (!installedRevit && !options.InstallNavisworks)
                {
                    throw new InvalidOperationException(
                        "The bundled Revit add-in requires Autodesk Revit running .NET 10 (e.g., Revit 2026.5+ / 2027), which is incompatible with the selected .NET 8 Revit host.");
                }
            }

            return true;
        }

        private static void InstallNavisworksInternal(string target, SetupOptions options, Action<string> log)
        {
            var installPath = NavisworksLocator.GetInstallPath(target);
            var plugInRoot = NavisworksLocator.GetPlugInRoot(target);
            Directory.CreateDirectory(plugInRoot);
            log("Installing Navisworks add-in to " + installPath);

            string backupPath = null;
            if (Directory.Exists(installPath))
            {
                backupPath = installPath + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                log("Existing Navisworks add-in found. Backing up to " + backupPath);
                Directory.Move(installPath, backupPath);
            }

            var staging = Path.Combine(Path.GetTempPath(), "BIMIssueManagerSetup-" + Guid.NewGuid().ToString("N"));
            try
            {
                Payload.ExtractTo(staging);
                CopyDirectory(staging, installPath);
                var uninstaller = Path.Combine(installPath, Program.UninstallerFileName);
                File.Copy(Assembly.GetExecutingAssembly().Location, uninstaller, true);

                if (!options.NoRegistry && IsAdministrator())
                {
                    RegisterUninstall(
                        Program.UninstallKeyName,
                        Program.ProductName + " 2027",
                        installPath,
                        uninstaller,
                        "--no-revit --install-path=\"" + installPath + "\"",
                        log);
                }

                if (backupPath != null)
                {
                    TryDeleteDirectory(backupPath);
                }

                log("Navisworks installation completed.");
            }
            catch
            {
                log("Navisworks installation failed. Restoring previous files.");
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
                catch
                {
                }

                throw;
            }
            finally
            {
                TryDeleteDirectory(staging);
            }
        }

        private static bool InstallRevitInternal(string addinsRoot, SetupOptions options, Action<string> log)
        {
            Directory.CreateDirectory(addinsRoot);
            var installFolder = RevitLocator.GetInstallFolder(addinsRoot);
            var manifestPath = RevitLocator.GetManifestPath(addinsRoot);
            log("Installing Revit add-in into " + installFolder);

            string backupFolder = null;
            string backupManifest = null;
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            if (Directory.Exists(installFolder))
            {
                backupFolder = installFolder + ".backup-" + stamp;
                Directory.Move(installFolder, backupFolder);
            }

            if (File.Exists(manifestPath))
            {
                backupManifest = manifestPath + ".backup-" + stamp;
                File.Move(manifestPath, backupManifest);
            }

            var staging = Path.Combine(Path.GetTempPath(), "BIMIssueManagerRevitSetup-" + Guid.NewGuid().ToString("N"));
            try
            {
                Payload.ExtractResourceTo("revit-payload.zip", staging);

                var hostMajor = RevitLocator.DetectHostDotNetMajor(addinsRoot);
                var payloadMajor = 10;
                var runtimeMarkerPath = Path.Combine(staging, "revit-runtime.txt");
                if (File.Exists(runtimeMarkerPath))
                {
                    try
                    {
                        var markerText = File.ReadAllText(runtimeMarkerPath);
                        if (markerText.IndexOf("net8.0", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            payloadMajor = 8;
                        }
                    }
                    catch
                    {
                    }
                }

                var net8StagingDir = Path.Combine(staging, "net8");
                if (hostMajor == 8 && Directory.Exists(net8StagingDir) && File.Exists(Path.Combine(net8StagingDir, "BIMIssueManager.Revit.dll")))
                {
                    log("Detected .NET 8 Revit host; selecting .NET 8 compatibility add-in payload.");
                    foreach (var net8File in Directory.GetFiles(net8StagingDir, "*", SearchOption.TopDirectoryOnly))
                    {
                        File.Copy(net8File, Path.Combine(staging, Path.GetFileName(net8File)), true);
                    }
                    payloadMajor = 8;
                }

                TryDeleteDirectory(net8StagingDir);
                if (File.Exists(runtimeMarkerPath))
                {
                    try { File.Delete(runtimeMarkerPath); } catch { }
                }

                if (payloadMajor > hostMajor)
                {
                    log("WARNING: Skipping Revit add-in deployment to " + addinsRoot + " because the host runs .NET " + hostMajor + " while this payload targets .NET " + payloadMajor + ".");
                    try
                    {
                        if (backupFolder != null && Directory.Exists(backupFolder)) Directory.Move(backupFolder, installFolder);
                        if (backupManifest != null && File.Exists(backupManifest)) File.Move(backupManifest, manifestPath);
                    }
                    catch
                    {
                    }
                    return false;
                }

                Directory.CreateDirectory(installFolder);

                var stagedManifest = Path.Combine(staging, Program.RevitManifestFileName);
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

                    var targetFile = Path.Combine(installFolder, file.Substring(staging.Length).TrimStart('\\'));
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

                var uninstaller = Path.Combine(installFolder, Program.RevitUninstallerFileName);
                File.Copy(Assembly.GetExecutingAssembly().Location, uninstaller, true);

                if (!options.NoRegistry && IsAdministrator())
                {
                    RegisterUninstall(
                        Program.RevitUninstallKeyName,
                        Program.RevitProductName,
                        installFolder,
                        uninstaller,
                        "--revit-only --revit-install-path=\"" + installFolder + "\"",
                        log);
                }

                TryDeleteDirectory(backupFolder);
                if (backupManifest != null && File.Exists(backupManifest))
                {
                    try { File.Delete(backupManifest); } catch { }
                }

                log("Revit add-in installation completed at " + addinsRoot);
                return true;
            }
            catch
            {
                log("Revit installation failed. Restoring previous files.");
                try
                {
                    if (Directory.Exists(installFolder)) Directory.Delete(installFolder, true);
                    if (File.Exists(manifestPath)) File.Delete(manifestPath);
                    if (backupFolder != null && Directory.Exists(backupFolder)) Directory.Move(backupFolder, installFolder);
                    if (backupManifest != null && File.Exists(backupManifest)) File.Move(backupManifest, manifestPath);
                }
                catch
                {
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
            var uninstallBothOnBareCli = options.Uninstall
                && !options.RevitExplicit
                && string.IsNullOrWhiteSpace(options.TargetPath)
                && string.IsNullOrWhiteSpace(options.InstallPath);
            var nwPath = options.InstallNavisworks ? ResolveInstalledNavisworksPath(options, log) : null;
            var revitPath = (options.InstallRevit || uninstallBothOnBareCli)
                ? ResolveInstalledRevitPath(options, log)
                : null;

            if (nwPath == null && revitPath == null)
            {
                throw new InvalidOperationException(
                    "BIM Issue Manager is not installed for the selected application(s).");
            }

            if (nwPath != null)
            {
                EnsureNavisworksClosed(options, log);
                EnsureSafeToRemoveNavisworks(nwPath);
                options.InstallPath = nwPath;
            }

            if (revitPath != null)
            {
                EnsureRevitClosed(options, log);
                EnsureSafeToRemoveRevit(revitPath);
                options.RevitInstallPath = revitPath;
            }

            var needsElevation = !options.NoRegistry
                || (nwPath != null && IsProtectedSystemPath(nwPath))
                || (revitPath != null && RevitLocator.IsProgramDataPath(revitPath));

            if (needsElevation && !IsAdministrator() && !options.Elevated)
            {
                options.Uninstall = true;
                Elevate(options, log);
                return true;
            }

            var exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var runningFromInstalledDir = (nwPath != null && string.Equals(exeDir, nwPath, StringComparison.OrdinalIgnoreCase))
                || (revitPath != null && string.Equals(exeDir, revitPath, StringComparison.OrdinalIgnoreCase));
            if (!options.FromTemp && runningFromInstalledDir)
            {
                RelaunchFromTemp(options, log);
                return false;
            }

            if (nwPath != null)
            {
                log("Removing Navisworks add-in " + nwPath);
                if (!options.NoRegistry && IsAdministrator())
                {
                    Registry.LocalMachine.DeleteSubKeyTree(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.UninstallKeyName,
                        false);
                }

                DeleteDirectoryWithRetry(nwPath, log);
            }

            if (revitPath != null)
            {
                var parent = Path.GetDirectoryName(revitPath);
                var manifestPath = string.IsNullOrWhiteSpace(parent)
                    ? null
                    : Path.Combine(parent, Program.RevitManifestFileName);
                if (!string.IsNullOrWhiteSpace(manifestPath) && File.Exists(manifestPath))
                {
                    log("Removing Revit manifest " + manifestPath);
                    File.Delete(manifestPath);
                }

                log("Removing Revit add-in " + revitPath);
                if (!options.NoRegistry && IsAdministrator())
                {
                    Registry.LocalMachine.DeleteSubKeyTree(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.RevitUninstallKeyName,
                        false);
                }

                DeleteDirectoryWithRetry(revitPath, log);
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

        private static string ResolveNavisworksTarget(SetupOptions options, Action<string> log)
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

        private static string ResolveRevitTarget(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.RevitTargetPath))
            {
                return RevitLocator.NormalizeTargetPath(options.RevitTargetPath, options.RevitPerUser);
            }

            var year = !string.IsNullOrWhiteSpace(options.RevitYear)
                ? options.RevitYear
                : RevitLocator.DetectBestYear();
            var resolved = RevitLocator.GetAddinsFolder(year, options.RevitPerUser);
            log("Target Revit Addins folder: " + resolved);
            return resolved;
        }

        private static string ResolveInstalledNavisworksPath(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.InstallPath) && Directory.Exists(options.InstallPath))
            {
                return options.InstallPath.TrimEnd('\\');
            }

            if (!string.IsNullOrWhiteSpace(options.TargetPath))
            {
                var explicitInstall = NavisworksLocator.GetInstallPath(options.TargetPath.TrimEnd('\\'));
                if (Directory.Exists(explicitInstall))
                {
                    return explicitInstall;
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
            catch
            {
            }

            var exePath = Assembly.GetExecutingAssembly().Location;
            var exeDirectory = Path.GetDirectoryName(exePath);
            if (string.Equals(Path.GetFileName(exePath), Program.UninstallerFileName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(exeDirectory)
                && File.Exists(Path.Combine(exeDirectory, "BIMIssueManager.AddIn.dll")))
            {
                return exeDirectory;
            }

            var target = NavisworksLocator.Detect();
            if (target == null)
            {
                return null;
            }

            var installPath = NavisworksLocator.GetInstallPath(target);
            return Directory.Exists(installPath) ? installPath : null;
        }

        private static string ResolveInstalledRevitPath(SetupOptions options, Action<string> log)
        {
            if (!string.IsNullOrWhiteSpace(options.RevitInstallPath) && Directory.Exists(options.RevitInstallPath))
            {
                return options.RevitInstallPath.TrimEnd('\\');
            }

            if (!string.IsNullOrWhiteSpace(options.RevitTargetPath))
            {
                var norm = RevitLocator.NormalizeTargetPath(options.RevitTargetPath, options.RevitPerUser);
                var fromTarget = RevitLocator.GetInstallFolder(norm);
                if (Directory.Exists(fromTarget))
                {
                    return fromTarget;
                }
            }

            var exePath = Assembly.GetExecutingAssembly().Location;
            var exeDirectory = Path.GetDirectoryName(exePath);
            if (string.Equals(Path.GetFileName(exePath), Program.RevitUninstallerFileName, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(exeDirectory)
                && File.Exists(Path.Combine(exeDirectory, Program.RevitMainDllFileName)))
            {
                return exeDirectory;
            }

            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.RevitUninstallKeyName))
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
            catch
            {
            }

            foreach (var year in RevitLocator.SupportedYears)
            {
                var machine = RevitLocator.GetInstallFolder(RevitLocator.GetAddinsFolder(year, false));
                if (Directory.Exists(machine)) return machine;
                var user = RevitLocator.GetInstallFolder(RevitLocator.GetAddinsFolder(year, true));
                if (Directory.Exists(user)) return user;
            }

            return null;
        }

        private static void EnsureSafeToRemoveNavisworks(string installPath)
        {
            var hasAddIn = File.Exists(Path.Combine(installPath, "BIMIssueManager.AddIn.dll"));
            var hasUninstaller = File.Exists(Path.Combine(installPath, Program.UninstallerFileName));
            if (!hasAddIn && !hasUninstaller)
            {
                throw new InvalidOperationException(
                    "Refusing to remove folder because it does not contain BIM Issue Manager (Navisworks): " + installPath);
            }
        }

        private static void EnsureSafeToRemoveRevit(string installPath)
        {
            var hasAddIn = File.Exists(Path.Combine(installPath, Program.RevitMainDllFileName));
            var hasUninstaller = File.Exists(Path.Combine(installPath, Program.RevitUninstallerFileName));
            if (!hasAddIn && !hasUninstaller)
            {
                throw new InvalidOperationException(
                    "Refusing to remove folder because it does not contain BIM Issue Manager (Revit): " + installPath);
            }
        }

        private static void RegisterUninstall(
            string keyName,
            string displayName,
            string installPath,
            string uninstallerPath,
            string extraUninstallArgs,
            Action<string> log)
        {
            var extra = string.IsNullOrWhiteSpace(extraUninstallArgs) ? string.Empty : (" " + extraUninstallArgs);
            using (var key = Registry.LocalMachine.CreateSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + keyName))
            {
                key.SetValue("DisplayName", displayName);
                key.SetValue("DisplayVersion", GetProductVersion());
                key.SetValue("Publisher", "BIM Issue Manager");
                key.SetValue("InstallLocation", installPath);
                key.SetValue("DisplayIcon", uninstallerPath);
                key.SetValue("UninstallString", "\"" + uninstallerPath + "\" --uninstall" + extra);
                key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" --uninstall --silent" + extra);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", (int)Math.Max(1, GetDirectorySize(installPath) / 1024), RegistryValueKind.DWord);
            }

            log("Registered in Apps & Features as \"" + displayName + "\".");
        }

        private static bool RequiresElevationForInstall(SetupOptions options, string nwTarget, string revitRoot)
        {
            if (options.RevitPerUser && !options.InstallNavisworks && (revitRoot == null || !RevitLocator.IsProgramDataPath(revitRoot)) && !IsAdministrator())
            {
                options.NoRegistry = true;
            }

            return !options.NoRegistry
                || (nwTarget != null && IsProtectedSystemPath(nwTarget))
                || (revitRoot != null && RevitLocator.IsProgramDataPath(revitRoot));
        }

        private static bool IsProtectedSystemPath(string path)
        {
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return (!string.IsNullOrWhiteSpace(pf) && path.StartsWith(pf, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(pd) && path.StartsWith(pd, StringComparison.OrdinalIgnoreCase));
        }

        private static void RelaunchFromTemp(SetupOptions options, Action<string> log)
        {
            var temporary = Path.Combine(Path.GetTempPath(), Program.UninstallerFileName);
            File.Copy(Assembly.GetExecutingAssembly().Location, temporary, true);
            log("Restarting the uninstaller from temporary folder.");
            var arguments = "--uninstall --silent --from-temp"
                + (options.InstallNavisworks ? string.Empty : " --no-navisworks")
                + (options.InstallRevit ? " --with-revit" : " --no-revit")
                + (string.IsNullOrWhiteSpace(options.InstallPath) ? string.Empty : " --install-path=\"" + options.InstallPath + "\"")
                + (string.IsNullOrWhiteSpace(options.TargetPath) ? string.Empty : " --target=\"" + options.TargetPath + "\"")
                + (string.IsNullOrWhiteSpace(options.RevitInstallPath) ? string.Empty : " --revit-install-path=\"" + options.RevitInstallPath + "\"")
                + (string.IsNullOrWhiteSpace(options.RevitTargetPath) ? string.Empty : " --revit-target=\"" + options.RevitTargetPath + "\"")
                + (options.Force ? " --force" : string.Empty)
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
                + (options.InstallNavisworks ? string.Empty : " --no-navisworks")
                + (options.InstallRevit ? " --with-revit" : " --no-revit")
                + (options.Force ? " --force" : string.Empty)
                + (options.NoRegistry ? " --no-registry" : string.Empty)
                + (options.RevitPerUser ? " --revit-per-user" : string.Empty)
                + (options.RemoveData ? " --remove-data" : string.Empty)
                + (string.IsNullOrWhiteSpace(options.InstallPath) ? string.Empty : " --install-path=\"" + options.InstallPath + "\"")
                + (string.IsNullOrWhiteSpace(options.TargetPath) ? string.Empty : " --target=\"" + options.TargetPath + "\"")
                + (string.IsNullOrWhiteSpace(options.RevitYear) ? string.Empty : " --revit-year=\"" + options.RevitYear + "\"")
                + (string.IsNullOrWhiteSpace(options.RevitInstallPath) ? string.Empty : " --revit-install-path=\"" + options.RevitInstallPath + "\"")
                + (string.IsNullOrWhiteSpace(options.RevitTargetPath) ? string.Empty : " --revit-target=\"" + options.RevitTargetPath + "\"");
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
                    throw new InvalidOperationException("Elevated setup failed (exit code " + process.ExitCode + ").");
                }
            }
        }

        private static void EnsureNavisworksClosed(SetupOptions options, Action<string> log)
        {
            var running = Process.GetProcessesByName("Roamer").Concat(Process.GetProcessesByName("Navisworks")).Any();
            if (!running) return;
            if (options.Force)
            {
                log("Navisworks is running; continuing because --force was used.");
                return;
            }

            throw new InvalidOperationException("Navisworks is running. Close Navisworks Manage 2027 and run setup again.");
        }

        private static void EnsureRevitClosed(SetupOptions options, Action<string> log)
        {
            var running = Process.GetProcessesByName("Revit").Any();
            if (!running) return;
            if (options.Force)
            {
                log("Autodesk Revit is running; continuing because --force was used.");
                return;
            }

            throw new InvalidOperationException("Autodesk Revit is running. Close Revit and run setup again.");
        }

        private static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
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
                return Directory.GetFiles(path, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
            }
            catch
            {
                return 0;
            }
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(destination, directory.Substring(source.Length).TrimStart('\\')));
            }

            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(destination, file.Substring(source.Length).TrimStart('\\'));
                var parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Copy(file, target, true);
            }
        }

        private static void DeleteDirectoryWithRetry(string path, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            // Wait for parent/grandparent uninstaller processes to release file locks before deleting.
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
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly SetupOptions _options;
        private readonly CheckBox _nwCheckBox;
        private readonly TextBox _nwTargetBox;
        private readonly Button _nwBrowseButton;
        private readonly Label _nwStatusLabel;

        private readonly CheckBox _revitCheckBox;
        private readonly ComboBox _revitYearCombo;
        private readonly TextBox _revitTargetBox;
        private readonly Button _revitBrowseButton;
        private readonly Label _revitStatusLabel;

        private readonly TextBox _logBox;
        private readonly Button _installButton;
        private readonly Button _uninstallButton;
        private readonly Button _closeButton;
        private bool _updatingRevitPath;

        public SetupForm(SetupOptions options)
        {
            _options = options;

            Text = "BIM Issue Manager Setup (Navisworks + Revit)";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(630, 560);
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
                Text = "Unified Setup for Navisworks Manage 2027 & Autodesk Revit 2025–2027 · v" + GetVersion()
            });

            var nwDetected = !string.IsNullOrWhiteSpace(options.TargetPath)
                ? options.TargetPath
                : NavisworksLocator.Detect();
            var hasRevitPayload = Payload.HasResource("revit-payload.zip");
            var revitInstalled = RevitLocator.HasAnyRevitInstalled();

            _nwCheckBox = new CheckBox
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(18, 82),
                Text = "Install Autodesk Navisworks Manage 2027 Add-in",
                Checked = options.InstallNavisworks && (!string.IsNullOrEmpty(nwDetected) || !options.RevitExplicit)
            };
            _nwCheckBox.CheckedChanged += (s, e) => UpdateTargetEnableStates();

            _nwTargetBox = new TextBox
            {
                Left = 36,
                Top = 108,
                Width = 480,
                Text = nwDetected ?? string.Empty
            };
            _nwTargetBox.TextChanged += (s, e) => UpdateStatus();

            _nwBrowseButton = new Button
            {
                Left = 524,
                Top = 106,
                Text = "Browse...",
                Width = 88
            };
            _nwBrowseButton.Click += (s, e) => BrowseNavisworks();

            _nwStatusLabel = new Label
            {
                AutoSize = false,
                Left = 36,
                Top = 135,
                Width = 576,
                Height = 20,
                ForeColor = Color.FromArgb(0x47, 0x55, 0x69)
            };

            _revitCheckBox = new CheckBox
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(18, 168),
                Text = "Install Autodesk Revit Add-in (2025–2027 Resolve & Reply + 3D Pushpins)",
                Enabled = hasRevitPayload,
                Checked = hasRevitPayload && (options.InstallRevit || revitInstalled)
            };
            _revitCheckBox.CheckedChanged += (s, e) => UpdateTargetEnableStates();

            _revitYearCombo = new ComboBox
            {
                Left = 36,
                Top = 194,
                Width = 170,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            var bestYear = !string.IsNullOrWhiteSpace(options.RevitYear)
                ? options.RevitYear
                : RevitLocator.DetectBestYear();
            var selectIdx = 0;
            for (var i = 0; i < RevitLocator.SupportedYears.Length; i++)
            {
                var y = RevitLocator.SupportedYears[i];
                _revitYearCombo.Items.Add(RevitLocator.IsYearInstalled(y) ? ("Revit " + y + " (Detected)") : ("Revit " + y));
                if (string.Equals(y, bestYear, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = i;
                }
            }

            _revitYearCombo.SelectedIndex = selectIdx;
            _revitYearCombo.SelectedIndexChanged += (s, e) => SyncRevitTargetFromYear();

            _revitTargetBox = new TextBox
            {
                Left = 214,
                Top = 195,
                Width = 302
            };
            _revitTargetBox.TextChanged += (s, e) =>
            {
                if (!_updatingRevitPath)
                {
                    UpdateStatus();
                }
            };

            _revitBrowseButton = new Button
            {
                Left = 524,
                Top = 193,
                Text = "Browse...",
                Width = 88
            };
            _revitBrowseButton.Click += (s, e) => BrowseRevit();

            _revitStatusLabel = new Label
            {
                AutoSize = false,
                Left = 36,
                Top = 223,
                Width = 576,
                Height = 20,
                ForeColor = Color.FromArgb(0x47, 0x55, 0x69)
            };

            _logBox = new TextBox
            {
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 8.25F),
                Left = 18,
                Top = 254,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Size = new Size(594, 224)
            };

            _installButton = new Button
            {
                BackColor = Color.FromArgb(0x0F, 0x6C, 0xBD),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                Location = new Point(348, 496),
                Size = new Size(84, 34),
                Text = "Install"
            };
            _installButton.FlatAppearance.BorderSize = 0;
            _installButton.Click += (s, e) => RunInstall();

            _uninstallButton = new Button
            {
                BackColor = Color.FromArgb(0xEE, 0xF2, 0xF7),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(0xB4, 0x23, 0x18),
                Location = new Point(440, 496),
                Size = new Size(94, 34),
                Text = "Uninstall"
            };
            _uninstallButton.FlatAppearance.BorderColor = Color.FromArgb(0xCB, 0xD5, 0xE1);
            _uninstallButton.Click += (s, e) => RunUninstall();

            _closeButton = new Button
            {
                BackColor = Color.FromArgb(0xEE, 0xF2, 0xF7),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(0x0F, 0x17, 0x2A),
                Location = new Point(542, 496),
                Size = new Size(70, 34),
                Text = "Close"
            };
            _closeButton.FlatAppearance.BorderColor = Color.FromArgb(0xCB, 0xD5, 0xE1);
            _closeButton.Click += (s, e) => Close();

            Controls.Add(header);
            Controls.Add(_nwCheckBox);
            Controls.Add(_nwTargetBox);
            Controls.Add(_nwBrowseButton);
            Controls.Add(_nwStatusLabel);
            Controls.Add(_revitCheckBox);
            Controls.Add(_revitYearCombo);
            Controls.Add(_revitTargetBox);
            Controls.Add(_revitBrowseButton);
            Controls.Add(_revitStatusLabel);
            Controls.Add(_logBox);
            Controls.Add(_installButton);
            Controls.Add(_uninstallButton);
            Controls.Add(_closeButton);

            if (!string.IsNullOrWhiteSpace(options.RevitTargetPath))
            {
                _updatingRevitPath = true;
                _revitTargetBox.Text = RevitLocator.NormalizeTargetPath(options.RevitTargetPath, options.RevitPerUser);
                _updatingRevitPath = false;
            }
            else
            {
                SyncRevitTargetFromYear();
            }

            UpdateTargetEnableStates();
        }

        private string GetSelectedRevitYear()
        {
            var idx = _revitYearCombo.SelectedIndex;
            if (idx >= 0 && idx < RevitLocator.SupportedYears.Length)
            {
                return RevitLocator.SupportedYears[idx];
            }

            return "2026";
        }

        private void SyncRevitTargetFromYear()
        {
            _updatingRevitPath = true;
            _revitTargetBox.Text = RevitLocator.GetAddinsFolder(GetSelectedRevitYear(), _options.RevitPerUser);
            _updatingRevitPath = false;
            UpdateStatus();
        }

        private void UpdateTargetEnableStates()
        {
            _nwTargetBox.Enabled = _nwCheckBox.Checked;
            _nwBrowseButton.Enabled = _nwCheckBox.Checked;
            _revitYearCombo.Enabled = _revitCheckBox.Checked;
            _revitTargetBox.Enabled = _revitCheckBox.Checked;
            _revitBrowseButton.Enabled = _revitCheckBox.Checked;
            UpdateStatus();
        }

        private static string GetVersion()
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version == null ? "1.0.0.0" : version.ToString();
        }

        private void BrowseNavisworks()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Select the Navisworks Manage 2027 folder", ShowNewFolderButton = false })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _nwTargetBox.Text = dialog.SelectedPath;
                    UpdateStatus();
                }
            }
        }

        private void BrowseRevit()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Select Autodesk Revit Addins folder (e.g. C:\\ProgramData\\Autodesk\\Revit\\Addins\\2026)", ShowNewFolderButton = true })
            {
                if (Directory.Exists(_revitTargetBox.Text.Trim())) dialog.SelectedPath = _revitTargetBox.Text.Trim();
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _revitTargetBox.Text = RevitLocator.NormalizeTargetPath(dialog.SelectedPath, _options.RevitPerUser);
                    UpdateStatus();
                }
            }
        }

        private void UpdateStatus()
        {
            if (!_nwCheckBox.Checked)
            {
                _nwStatusLabel.ForeColor = Color.FromArgb(0x7B, 0x87, 0x94);
                _nwStatusLabel.Text = "Skipped.";
            }
            else
            {
                var nwTarget = _nwTargetBox.Text.Trim();
                if (string.IsNullOrWhiteSpace(nwTarget))
                {
                    _nwStatusLabel.ForeColor = Color.FromArgb(0xB4, 0x23, 0x18);
                    _nwStatusLabel.Text = "Navisworks Manage 2027 was not detected.";
                }
                else if (NavisworksLocator.IsValidTarget(nwTarget))
                {
                    _nwStatusLabel.ForeColor = Color.FromArgb(0x15, 0x80, 0x3D);
                    _nwStatusLabel.Text = Directory.Exists(NavisworksLocator.GetInstallPath(nwTarget))
                        ? "Existing Navisworks add-in found — will upgrade."
                        : "Ready to install Navisworks add-in.";
                }
                else
                {
                    _nwStatusLabel.ForeColor = Color.FromArgb(0xB4, 0x53, 0x09);
                    _nwStatusLabel.Text = "This folder does not look like a Navisworks installation.";
                }
            }

            if (!_revitCheckBox.Checked)
            {
                _revitStatusLabel.ForeColor = Color.FromArgb(0x7B, 0x87, 0x94);
                _revitStatusLabel.Text = Payload.HasResource("revit-payload.zip") ? "Skipped." : "Revit payload not bundled.";
            }
            else
            {
                var revitTarget = RevitLocator.NormalizeTargetPath(_revitTargetBox.Text.Trim(), _options.RevitPerUser);
                if (!RevitLocator.IsValidTarget(revitTarget))
                {
                    _revitStatusLabel.ForeColor = Color.FromArgb(0xB4, 0x23, 0x18);
                    _revitStatusLabel.Text = "Choose a valid Revit Addins folder.";
                }
                else
                {
                    var installed = Directory.Exists(RevitLocator.GetInstallFolder(revitTarget)) || File.Exists(RevitLocator.GetManifestPath(revitTarget));
                    _revitStatusLabel.ForeColor = Color.FromArgb(0x15, 0x80, 0x3D);
                    _revitStatusLabel.Text = installed
                        ? "Existing Revit add-in found — will upgrade."
                        : "Ready to install BIM Issue Manager for Revit " + GetSelectedRevitYear() + ".";
                }
            }
        }

        private void RunInstall()
        {
            if (!_nwCheckBox.Checked && !_revitCheckBox.Checked)
            {
                MessageBox.Show(this, "Check Navisworks and/or Revit to install.", "BIM Issue Manager Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _options.InstallNavisworks = _nwCheckBox.Checked;
            _options.TargetPath = _nwTargetBox.Text.Trim();
            _options.InstallRevit = _revitCheckBox.Checked;
            _options.RevitYear = GetSelectedRevitYear();
            _options.RevitTargetPath = RevitLocator.NormalizeTargetPath(_revitTargetBox.Text.Trim(), _options.RevitPerUser);

            SetBusy(true);
            AppendLog("Installing selected add-in(s)...");
            try
            {
                InstallerEngine.Install(_options, AppendLog);
                AppendLog("Done.");
                UpdateStatus();
                MessageBox.Show(this, "BIM Issue Manager installation completed cleanly.", "BIM Issue Manager Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception exception)
            {
                AppendLog("ERROR: " + exception.Message);
                MessageBox.Show(this, exception.Message, "Installation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void RunUninstall()
        {
            if (!_nwCheckBox.Checked && !_revitCheckBox.Checked)
            {
                MessageBox.Show(this, "Check Navisworks and/or Revit to uninstall.", "Uninstall BIM Issue Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var confirmation = MessageBox.Show(
                this,
                "Remove the selected BIM Issue Manager add-in(s)? Local issue databases in %LOCALAPPDATA% are kept.",
                "Uninstall BIM Issue Manager",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmation != DialogResult.Yes) return;

            _options.InstallNavisworks = _nwCheckBox.Checked;
            _options.TargetPath = _nwTargetBox.Text.Trim();
            _options.InstallRevit = _revitCheckBox.Checked;
            _options.RevitExplicit = true;
            _options.RevitTargetPath = RevitLocator.NormalizeTargetPath(_revitTargetBox.Text.Trim(), _options.RevitPerUser);

            SetBusy(true);
            AppendLog("Uninstalling...");
            try
            {
                InstallerEngine.Uninstall(_options, AppendLog);
                AppendLog("Done.");
                UpdateStatus();
            }
            catch (Exception exception)
            {
                AppendLog("ERROR: " + exception.Message);
                MessageBox.Show(this, exception.Message, "Uninstall failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            var line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message;
            _logBox.AppendText(line + Environment.NewLine);
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "BIMIssueManagerSetup.log"), line + Environment.NewLine);
            }
            catch
            {
            }

            Application.DoEvents();
        }
    }
}
