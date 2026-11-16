using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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

    internal sealed class DatabaseLockRecord
    {
        public string Owner { get; set; } = string.Empty;
        public string Machine { get; set; } = string.Empty;
        public string SessionId { get; set; } = string.Empty;
        public DateTime AcquiredAtUtc { get; set; }
        public DateTime HeartbeatUtc { get; set; }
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

        public static string GetModelKeyHash(string modelKey)
        {
            if (string.IsNullOrWhiteSpace(modelKey))
            {
                throw new ArgumentException("Model key is required.", nameof(modelKey));
            }

            using (var sha256 = SHA256.Create())
            {
                var keyBytes = Encoding.UTF8.GetBytes(modelKey.Trim().ToUpperInvariant());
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

            return Path.Combine(localAppData, "BIMIssueManager", modelFolder, "issues.db");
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
                if (!Path.IsPathRooted(trimmed))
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
                return Path.Combine(siblingFolder, "issues.db");
            }
            catch
            {
                return null;
            }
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
                if (!Path.IsPathRooted(root))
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
                return Path.Combine(root, safeName + "_" + shortHash, "issues.db");
            }
            catch
            {
                return null;
            }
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

        public static DatabaseLockRecord TryReadActiveLock(string databasePath)
        {
            var lockPath = GetLockFilePath(databasePath);
            if (!File.Exists(lockPath))
            {
                return null;
            }

            try
            {
                string[] lines;
                using (var stream = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    lines = reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                }

                var record = new DatabaseLockRecord();
                foreach (var line in lines)
                {
                    var eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    var key = line.Substring(0, eq).Trim();
                    var val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "Owner":
                            record.Owner = val;
                            break;
                        case "Machine":
                            record.Machine = val;
                            break;
                        case "SessionId":
                            record.SessionId = val;
                            break;
                        case "AcquiredAtUtc":
                            if (DateTime.TryParseExact(val, "O", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var acq))
                            {
                                record.AcquiredAtUtc = acq;
                            }
                            break;
                        case "HeartbeatUtc":
                            if (DateTime.TryParseExact(val, "O", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var hb))
                            {
                                record.HeartbeatUtc = hb;
                            }
                            break;
                    }
                }

                if (record.HeartbeatUtc == default)
                {
                    record.HeartbeatUtc = File.GetLastWriteTimeUtc(lockPath);
                }

                if (record.HeartbeatUtc + StaleLockTimeout < DateTime.UtcNow)
                {
                    return null;
                }

                return record;
            }
            catch
            {
                return null;
            }
        }

        public static void WriteLockFile(string databasePath, string sessionId, DateTime acquiredAtUtc)
        {
            var lockPath = GetLockFilePath(databasePath);
            var dir = Path.GetDirectoryName(lockPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var content = string.Join(
                Environment.NewLine,
                "Owner=" + Environment.UserName,
                "Machine=" + Environment.MachineName,
                "SessionId=" + sessionId,
                "AcquiredAtUtc=" + acquiredAtUtc.ToString("O", CultureInfo.InvariantCulture),
                "HeartbeatUtc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));

            using (var stream = new FileStream(lockPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        public static void TryDeleteOwnLockFile(string databasePath, string sessionId)
        {
            try
            {
                var lockPath = GetLockFilePath(databasePath);
                if (!File.Exists(lockPath))
                {
                    return;
                }

                var current = TryReadActiveLock(databasePath);
                if (current == null || string.Equals(current.SessionId, sessionId, StringComparison.Ordinal))
                {
                    File.Delete(lockPath);
                }
            }
            catch
            {
            }
        }

        public static void CopyDirectoryContents(string sourceDir, string targetDir)
        {
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                return;
            }

            Directory.CreateDirectory(targetDir);
            foreach (var dirPath in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = dirPath.Substring(sourceDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                Directory.CreateDirectory(Path.Combine(targetDir, rel));
            }

            foreach (var filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = filePath.Substring(sourceDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var dst = Path.Combine(targetDir, rel);
                var dstParent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrWhiteSpace(dstParent))
                {
                    Directory.CreateDirectory(dstParent);
                }

                File.Copy(filePath, dst, true);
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
