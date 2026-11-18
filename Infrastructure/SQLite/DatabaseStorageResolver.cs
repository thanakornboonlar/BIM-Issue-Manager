using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    internal sealed class DatabaseLocationInfo
    {
        public string DatabasePath { get; set; } = string.Empty;
        public DatabaseStorageMode RequestedMode { get; set; }
        public DatabaseStorageMode EffectiveMode { get; set; }
        public bool IsFallbackToLocal { get; set; }
        public bool IsCloudSyncPath { get; set; }
        public string CloudProviderName { get; set; } = string.Empty;
        public bool IsNetworkUncPath { get; set; }
    }


    internal static class DatabaseStorageResolver
    {
        internal static readonly TimeSpan StaleLockTimeout = TimeSpan.FromMinutes(10);

        private static readonly KeyValuePair<string, string>[] CloudMarkers =
        {
            new KeyValuePair<string, string>("onedrive", "OneDrive"),
            new KeyValuePair<string, string>("google drive", "Google Drive"),
            new KeyValuePair<string, string>("googledrive", "Google Drive"),
            new KeyValuePair<string, string>("my drive", "Google Drive"),
            new KeyValuePair<string, string>("dropbox", "Dropbox"),
            new KeyValuePair<string, string>("sharepoint", "SharePoint"),
            new KeyValuePair<string, string>("box sync", "Box"),
            new KeyValuePair<string, string>("iclouddrive", "iCloud Drive")
        };

        [System.Runtime.InteropServices.DllImport("mpr.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int WNetGetConnection(string drive, StringBuilder remote, ref int capacity);

        internal static bool IsAbsoluteModelPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var value = path.Trim().Replace('/', '\\');
            if (value.StartsWith(@"\\?\", StringComparison.Ordinal) || value.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
            if (value.StartsWith(@"\\", StringComparison.Ordinal))
                return value.Substring(2).Split('\\').Take(2).Count(part => part.Length > 0) == 2;
            return value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' && value[2] == '\\';
        }

        internal static string CanonicalPath(string path, Func<string,string> resolveDrive = null)
        {
            var full = Path.GetFullPath(path.Trim());
            if (full.Length > Path.GetPathRoot(full).Length) full = full.TrimEnd(Path.DirectorySeparatorChar);
            if (full.Length > 2 && full[1] == ':')
            {
                var remote = (resolveDrive ?? ResolveDrive)(full.Substring(0, 2));
                if (remote != null) full = remote.TrimEnd(Path.DirectorySeparatorChar) + full.Substring(2);
            }
            return full;
        }

        private static string ResolveDrive(string drive)
        {
            int capacity = 32768;
            var remote = new StringBuilder(capacity);
            var result = WNetGetConnection(drive, remote, ref capacity);
            if (result == 0) return remote.ToString();
            if (result == 2250 || result == 1200) return null;
            throw new IOException("Unable to resolve storage drive mapping (" + result + ").");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            internal uint Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Modified;
            internal uint Volume, SizeHigh, SizeLow, Links, FileHigh, FileLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);

        private static string DirectoryIdentity(DirectoryInfo directory)
        {
            using var handle = CreateFile(directory.FullName, 0, FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, 3, 0x02000000, IntPtr.Zero); // OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) || (info.FileLow == 0 && info.FileHigh == 0))
                throw new IOException("Unable to verify physical storage identity for " + directory.Name);
            return string.Format(CultureInfo.InvariantCulture, "{0:X8}{1:X8}{2:X8}", info.Volume, info.FileHigh, info.FileLow);
        }

        private static bool ContainsPhysicalDirectory(DirectoryInfo ancestor, DirectoryInfo path)
        {
            if (!ancestor.Exists) return false;
            var identity = DirectoryIdentity(ancestor);
            var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var parent = ancestor.Parent; parent != null; parent = parent.Parent) parents.Add(parent.FullName);
            for (var current = path; current != null && !parents.Contains(current.FullName); current = current.Parent)
                if (current.Exists && DirectoryIdentity(current) == identity) return true;
            return false;
        }

        internal static void CheckDistinctStorage(string source, string destination)
        {
            string DirectoryKey(string path)
            {
                var dir = CanonicalPath(Path.GetDirectoryName(Path.GetFullPath(path)));
                for (var current = new DirectoryInfo(dir); current != null; current = current.Parent)
                    if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Storage path contains a filesystem alias.");
                return dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            }
            var from = DirectoryKey(source);
            var to = DirectoryKey(destination);
            if (from.StartsWith(to, StringComparison.OrdinalIgnoreCase) || to.StartsWith(from, StringComparison.OrdinalIgnoreCase) ||
                ContainsPhysicalDirectory(new DirectoryInfo(from), new DirectoryInfo(to)) ||
                ContainsPhysicalDirectory(new DirectoryInfo(to), new DirectoryInfo(from)))
                throw new IOException("Source and destination storage overlap.");
        }

        public static string GetModelKeyHash(string modelKey)
        {
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                throw new ArgumentException("Model key is required.", nameof(modelKey));
            }

            return HashPath(CanonicalPath(modelKey));
        }

        // Frozen v17 locator. Used only to discover files with a previously issued key.
        internal static string LegacyPathHash(string modelKey) => HashPath(modelKey.Trim());

        private static string HashPath(string path)
        {
            using (var sha256 = SHA256.Create())
            {
                var keyBytes = Encoding.UTF8.GetBytes(path.ToUpperInvariant());
                var hash = sha256.ComputeHash(keyBytes);
                return BitConverter.ToString(hash)
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }

        public static string GetLocalAppDataDatabasePath(string modelKey)
        {
            var modelFolder = GetModelKeyHash(modelKey);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                throw new InvalidOperationException("The local application data folder is unavailable.");
            }

            var root = Path.Combine(localAppData, "BIMIssueManager");
            return LocateExisting(Path.Combine(root, modelFolder, "issues.db"),
                Path.Combine(root, LegacyPathHash(modelKey), "issues.db"));
        }

        private static string LocateExisting(string canonical, string legacy)
        {
            if (string.Equals(canonical, legacy, StringComparison.OrdinalIgnoreCase) || !File.Exists(legacy)) return canonical;
            if (File.Exists(canonical)) throw new InvalidDataException("Legacy identity requires adoption: two database locations exist.");
            return legacy;
        }

        public static DatabaseLocationInfo Resolve(
            string modelKey,
            DatabaseStorageMode requestedMode,
            string customSharedRoot)
        {
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                throw new ArgumentException("Model key is required.", nameof(modelKey));
            }

            if (requestedMode != DatabaseStorageMode.LocalAppData && !IsAbsoluteModelPath(modelKey))
                throw new IOException("Save the model before using shared storage.");
            if (requestedMode == DatabaseStorageMode.CustomSharedFolder && !string.IsNullOrWhiteSpace(customSharedRoot) &&
                IsNetworkPath(CanonicalPath(customSharedRoot)) && !IsNetworkPath(CanonicalPath(modelKey)))
                throw new IOException("Open the model through its UNC share before binding it to network storage.");
            string candidatePath = null;
            var effectiveMode = requestedMode;
            var fallback = false;

            if (requestedMode == DatabaseStorageMode.SharedSiblingFolder)
            {
                candidatePath = TryResolveSiblingPath(modelKey);
                if (string.IsNullOrWhiteSpace(candidatePath))
                {
                    candidatePath = GetLocalAppDataDatabasePath(modelKey);
                    effectiveMode = DatabaseStorageMode.LocalAppData;
                    fallback = true;
                }
            }
            else if (requestedMode == DatabaseStorageMode.CustomSharedFolder)
            {
                candidatePath = TryResolveCustomSharedPath(modelKey, customSharedRoot);
                if (string.IsNullOrWhiteSpace(candidatePath))
                {
                    candidatePath = GetLocalAppDataDatabasePath(modelKey);
                    effectiveMode = DatabaseStorageMode.LocalAppData;
                    fallback = true;
                }
            }
            else
            {
                candidatePath = GetLocalAppDataDatabasePath(modelKey);
                effectiveMode = DatabaseStorageMode.LocalAppData;
            }

            var isCloud = IsCloudSyncFolder(candidatePath, out var cloudProvider);
            var isUnc = IsNetworkPath(candidatePath);

            return new DatabaseLocationInfo
            {
                DatabasePath = candidatePath,
                RequestedMode = requestedMode,
                EffectiveMode = effectiveMode,
                IsFallbackToLocal = fallback,
                IsCloudSyncPath = isCloud,
                CloudProviderName = cloudProvider ?? string.Empty,
                IsNetworkUncPath = isUnc
            };
        }

        public static string TryResolveSiblingPath(string modelKey)
        {
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                return null;
            }

            try
            {
                var trimmed = modelKey.Trim();
                if (!IsAbsoluteModelPath(trimmed))
                {
                    return null;
                }

                var modelDir = Path.GetDirectoryName(trimmed);
                var baseName = Path.GetFileNameWithoutExtension(trimmed);
                if (string.IsNullOrWhiteSpace(modelDir) || string.IsNullOrWhiteSpace(baseName))
                {
                    return null;
                }

                if (!Directory.Exists(modelDir))
                {
                    return null;
                }

                var safeBase = SanitizeFolderSegment(baseName);
                var siblingFolder = Path.Combine(modelDir, safeBase + ".bimissues");
                if (!Path.GetExtension(trimmed).Equals(".nwf", StringComparison.OrdinalIgnoreCase))
                {
                    var alternate = Path.Combine(modelDir, SanitizeFolderSegment(Path.GetFileName(trimmed)) + ".bimissues");
                    if (Directory.Exists(alternate) || !Directory.Exists(siblingFolder)) siblingFolder = alternate;
                    else if (File.Exists(Path.Combine(siblingFolder, "issues.db")))
                    {
                        using var c = new System.Data.SQLite.SQLiteConnection(new System.Data.SQLite.SQLiteConnectionStringBuilder
                        { DataSource = Path.Combine(siblingFolder, "issues.db"), ReadOnly = true, FailIfMissing = true }.ToString());
                        c.Open();
                        using var query = c.CreateCommand();
                        query.CommandText = "SELECT 1 FROM sqlite_master WHERE name='DatabaseOwner'";
                        if (query.ExecuteScalar() != null && DatabaseOwner.Read(c).ModelPathHash != GetModelKeyHash(trimmed))
                            siblingFolder = alternate;
                    }
                }
                return Path.Combine(siblingFolder, "issues.db");
            }
            catch (InvalidDataException) { throw; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        public static string TryResolveCustomSharedPath(string modelKey, string customSharedRoot)
        {
            if (string.IsNullOrWhiteSpace(modelKey) || string.IsNullOrWhiteSpace(customSharedRoot))
            {
                return null;
            }

            try
            {
                var root = customSharedRoot.Trim();
                if (!IsAbsoluteModelPath(root))
                {
                    return null;
                }

                var baseName = Path.GetFileNameWithoutExtension(modelKey.Trim());
                if (string.IsNullOrWhiteSpace(baseName))
                {
                    baseName = "Model";
                }

                var safeName = SanitizeFolderSegment(baseName);
                if (safeName.Length > 40)
                {
                    safeName = safeName.Substring(0, 40);
                }

                var shortHash = GetModelKeyHash(modelKey).Substring(0, 8);
                return LocateExisting(Path.Combine(root, safeName + "_" + shortHash, "issues.db"),
                    Path.Combine(root, safeName + "_" + LegacyPathHash(modelKey).Substring(0, 8), "issues.db"));
            }
            catch (InvalidDataException) { throw; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        public static bool IsCloudSyncFolder(string path, out string providerName)
        {
            providerName = string.Empty;
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var lower = path.ToLowerInvariant();
            foreach (var marker in CloudMarkers)
            {
                if (lower.Contains(marker.Key))
                {
                    providerName = marker.Value;
                    return true;
                }
            }

            return false;
        }

        public static bool IsNetworkPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                if (path.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    return true;
                }

                var root = Path.GetPathRoot(path);
                if (!string.IsNullOrWhiteSpace(root))
                {
                    var drive = new DriveInfo(root);
                    return drive.DriveType == DriveType.Network;
                }
            }
            catch
            {
            }

            return false;
        }

        public static string GetLockFilePath(string databasePath)
        {
            return databasePath + ".bimlock";
        }

        public static bool ProbeWriteAccess(string databasePath, out string failureReason)
        {
            failureReason = string.Empty;
            try
            {
                if (File.Exists(databasePath))
                {
                    var attrs = File.GetAttributes(databasePath);
                    if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                    {
                        failureReason = "File attribute is Read-Only";
                        return false;
                    }
                }

                var dir = Path.GetDirectoryName(databasePath);
                if (string.IsNullOrWhiteSpace(dir))
                {
                    failureReason = "Directory unavailable";
                    return false;
                }

                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var probeFile = Path.Combine(dir, ".writeprobe_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var fs = new FileStream(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(1);
                }
                File.Delete(probeFile);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                failureReason = "Folder or file permission is Read-Only";
                return false;
            }
            catch (IOException ex)
            {
                failureReason = ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                failureReason = ex.Message;
                return false;
            }
        }


        public static void CopyDirectoryContents(string sourceDir, string targetDir)
        {
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                return;
            }

            if ((File.GetAttributes(sourceDir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Cannot copy storage through a filesystem alias.");
            Directory.CreateDirectory(targetDir);
            foreach (var entry in new DirectoryInfo(sourceDir).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Cannot copy linked storage contents.");
                var destination = Path.Combine(targetDir, entry.Name);
                if (entry is DirectoryInfo) CopyDirectoryContents(entry.FullName, destination);
                else File.Copy(entry.FullName, destination);
            }
        }

        private static string SanitizeFolderSegment(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var ch in name)
            {
                sb.Append(invalid.Contains(ch) ? '_' : ch);
            }

            var cleaned = sb.ToString().Trim(' ', '.');
            return string.IsNullOrWhiteSpace(cleaned) ? "Model" : cleaned;
        }
    }
}
