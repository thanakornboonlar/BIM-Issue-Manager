using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    internal static class OneDriveSyncChannelStore
    {
        internal const string ChannelMetadataFileName = "sync-channel.json";
        internal const string PackagesDirectoryName = "packages";
        internal const string SnapshotsDirectoryName = "snapshots";
        internal const string ArchiveDirectoryName = "archive";

        public static OneDriveSyncChannelMetadata CreateOrOpenChannel(
            string folderPath,
            string projectName,
            CoordinateSystemMode coordinateMode,
            string createdBy)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Path.IsPathRooted(folderPath))
            {
                throw new ArgumentException("A rooted OneDrive sync folder path is required.", nameof(folderPath));
            }

            EnsureChannelDirectories(folderPath);
            if (TryReadChannel(folderPath, out var existing))
            {
                return existing;
            }

            var resolvedProjectName = !string.IsNullOrWhiteSpace(projectName)
                ? projectName.Trim()
                : Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? "BIM Project";

            var metadata = new OneDriveSyncChannelMetadata
            {
                ChannelId = Guid.NewGuid(),
                ProjectName = resolvedProjectName,
                CoordinateMode = coordinateMode,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? Environment.UserName : createdBy.Trim()
            };

            WriteChannelMetadata(folderPath, metadata);
            return metadata;
        }

        public static bool TryReadChannel(string folderPath, out OneDriveSyncChannelMetadata metadata)
        {
            metadata = null;
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                return false;
            }

            var path = Path.Combine(folderPath, ChannelMetadataFileName);
            if (!File.Exists(path))
            {
                return false;
            }

            string json;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                json = reader.ReadToEnd();
            }

            var fields = ParseFlatJsonObject(json);
            if (!fields.TryGetValue("channelId", out var channelIdText)
                || !Guid.TryParse(channelIdText, out var channelId)
                || channelId == Guid.Empty)
            {
                return false;
            }

            var mode = CoordinateSystemMode.Shared;
            if (fields.TryGetValue("coordinateMode", out var modeText))
            {
                Enum.TryParse(modeText, true, out mode);
            }

            var createdAt = DateTime.UtcNow;
            if (fields.TryGetValue("createdAtUtc", out var createdText)
                && DateTime.TryParse(createdText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedCreated))
            {
                createdAt = parsedCreated.Kind == DateTimeKind.Utc ? parsedCreated : parsedCreated.ToUniversalTime();
            }

            metadata = new OneDriveSyncChannelMetadata
            {
                ChannelId = channelId,
                ProjectName = fields.TryGetValue("projectName", out var pName) ? pName : string.Empty,
                CoordinateMode = mode,
                CreatedAtUtc = createdAt,
                CreatedBy = fields.TryGetValue("createdBy", out var cBy) ? cBy : string.Empty
            };
            return true;
        }

        public static void EnsureChannelDirectories(string folderPath)
        {
            Directory.CreateDirectory(folderPath);
            Directory.CreateDirectory(Path.Combine(folderPath, PackagesDirectoryName));
            Directory.CreateDirectory(Path.Combine(folderPath, SnapshotsDirectoryName));
            Directory.CreateDirectory(Path.Combine(folderPath, ArchiveDirectoryName));
        }

        public static IList<string> EnumerateOrderedPackageFiles(string folderPath)
        {
            var ordered = new List<string>();
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                return ordered;
            }

            AddOrderedDirectoryFiles(Path.Combine(folderPath, SnapshotsDirectoryName), ordered);
            AddOrderedDirectoryFiles(Path.Combine(folderPath, PackagesDirectoryName), ordered);
            return ordered;
        }

        public static string BuildDeltaPackagePath(
            string folderPath,
            string actor,
            Guid packageId,
            DateTime utcNow)
        {
            var packagesDir = Path.Combine(folderPath, PackagesDirectoryName);
            Directory.CreateDirectory(packagesDir);
            var safeActor = SanitizeFileToken(actor);
            var timestamp = utcNow.ToUniversalTime().ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture);
            var shortId = (packageId == Guid.Empty ? Guid.NewGuid() : packageId).ToString("N").Substring(0, 8);
            return Path.Combine(packagesDir, timestamp + "_" + safeActor + "_" + shortId + ".bimsync");
        }

        public static int CompactChannel(
            string folderPath,
            IssueSyncService syncService,
            string modelDisplayName,
            string modelKey,
            Guid channelId,
            CoordinateSystemMode coordinateMode)
        {
            if (syncService == null)
            {
                throw new ArgumentNullException(nameof(syncService));
            }

            if (string.IsNullOrWhiteSpace(folderPath) || !Path.IsPathRooted(folderPath))
            {
                throw new ArgumentException("A rooted OneDrive sync folder path is required.", nameof(folderPath));
            }

            var binding = new OneDriveSyncBinding
            {
                FolderPath = folderPath,
                ChannelId = channelId,
                CoordinateMode = coordinateMode,
                AutoSyncEnabled = false
            };
            using var coordinator = new OneDriveAutoSyncCoordinator(syncService.Database, syncService, binding,
                modelKey, modelDisplayName, null, enableBackgroundTimers: false);
            return coordinator.CompactChannel();
        }

        internal static int CompactProcessedPackages(string folderPath, IssueSyncService syncService,
            string modelDisplayName, string modelKey, Guid channelId, CoordinateSystemMode coordinateMode,
            ISet<string> processedPackages)
        {
            EnsureChannelDirectories(folderPath);
            var packagesDir = Path.Combine(folderPath, PackagesDirectoryName);
            var snapshotsDir = Path.Combine(folderPath, SnapshotsDirectoryName);
            var archiveDir = Path.Combine(folderPath, ArchiveDirectoryName);

            var existingPackages = Directory.EnumerateFiles(packagesDir, "*.bimsync", SearchOption.TopDirectoryOnly)
                .Concat(Directory.EnumerateFiles(snapshotsDir, "*.bimsync", SearchOption.TopDirectoryOnly))
                .Where(path => processedPackages.Contains(path) && syncService.CanArchiveChannelPackage(path, channelId)).ToList();

            var shortId = Guid.NewGuid().ToString("N").Substring(0, 6);
            var stamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture);
            var baselinePath = Path.Combine(snapshotsDir, "baseline_" + stamp + "_" + shortId + ".bimsync");

            syncService.ExportPackage(
                baselinePath,
                SyncExportScope.AllPublished,
                null,
                null,
                true,
                true,
                true,
                modelDisplayName,
                modelKey,
                channelId,
                coordinateMode);

            var movedCount = 0;
            foreach (var oldFile in existingPackages)
            {
                if (string.Equals(oldFile, baselinePath, StringComparison.OrdinalIgnoreCase) || !File.Exists(oldFile))
                {
                    continue;
                }

                try
                {
                    var destName = Path.GetFileName(oldFile);
                    var destPath = Path.Combine(archiveDir, destName);
                    if (File.Exists(destPath))
                    {
                        destPath = Path.Combine(
                            archiveDir,
                            Path.GetFileNameWithoutExtension(destName) + "_" + Guid.NewGuid().ToString("N").Substring(0, 4) + ".bimsync");
                    }

                    File.Move(oldFile, destPath);
                    movedCount++;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return movedCount;
        }

        private static void AddOrderedDirectoryFiles(string directoryPath, List<string> target)
        {
            if (!Directory.Exists(directoryPath))
            {
                return;
            }

            var files = Directory.EnumerateFiles(directoryPath, "*.bimsync", SearchOption.TopDirectoryOnly)
                .Where(IsValidSyncPackageFile)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
            target.AddRange(files);
        }

        private static bool IsValidSyncPackageFile(string path)
        {
            var name = Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            if (name.StartsWith(".", StringComparison.Ordinal)
                || name.StartsWith("~$", StringComparison.Ordinal)
                || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                || name.IndexOf("-conflict", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            return name.EndsWith(".bimsync", StringComparison.OrdinalIgnoreCase);
        }

        private static string SanitizeFileToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "User";
            }

            var sb = new StringBuilder();
            foreach (var ch in raw.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')
                {
                    sb.Append(ch);
                }
            }

            return sb.Length > 0 ? sb.ToString().Substring(0, Math.Min(18, sb.Length)) : "User";
        }

        private static void WriteChannelMetadata(string folderPath, OneDriveSyncChannelMetadata metadata)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.Append("  \"channelId\": \"").Append(EscapeJson(metadata.ChannelId.ToString("D"))).AppendLine("\",");
            sb.Append("  \"projectName\": \"").Append(EscapeJson(metadata.ProjectName ?? string.Empty)).AppendLine("\",");
            sb.Append("  \"coordinateMode\": \"").Append(EscapeJson(metadata.CoordinateMode.ToString())).AppendLine("\",");
            sb.Append("  \"createdAtUtc\": \"").Append(EscapeJson(metadata.CreatedAtUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture))).AppendLine("\",");
            sb.Append("  \"createdBy\": \"").Append(EscapeJson(metadata.CreatedBy ?? string.Empty)).AppendLine("\"");
            sb.AppendLine("}");

            var targetPath = Path.Combine(folderPath, ChannelMetadataFileName);
            var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(targetPath))
                {
                    File.Replace(tempPath, targetPath, null);
                }
                else
                {
                    File.Move(tempPath, targetPath);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
                    catch { }
                }
            }
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ')
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:X4}", (int)ch);
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            return sb.ToString();
        }

        private static Dictionary<string, string> ParseFlatJsonObject(string json)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }

            var idx = 0;
            SkipWhitespace(json, ref idx);
            if (idx >= json.Length || json[idx] != '{')
            {
                return result;
            }
            idx++;

            while (idx < json.Length)
            {
                SkipWhitespace(json, ref idx);
                if (idx >= json.Length || json[idx] == '}')
                {
                    break;
                }

                if (json[idx] == ',')
                {
                    idx++;
                    continue;
                }

                var key = ReadJsonString(json, ref idx);
                if (key == null)
                {
                    break;
                }

                SkipWhitespace(json, ref idx);
                if (idx >= json.Length || json[idx] != ':')
                {
                    break;
                }
                idx++;

                SkipWhitespace(json, ref idx);
                var val = ReadJsonScalar(json, ref idx);
                result[key] = val ?? string.Empty;
            }

            return result;
        }

        private static void SkipWhitespace(string text, ref int idx)
        {
            while (idx < text.Length && char.IsWhiteSpace(text[idx]))
            {
                idx++;
            }
        }

        private static string ReadJsonString(string text, ref int idx)
        {
            if (idx >= text.Length || text[idx] != '"')
            {
                return null;
            }

            idx++;
            var sb = new StringBuilder();
            while (idx < text.Length)
            {
                var ch = text[idx++];
                if (ch == '"')
                {
                    return sb.ToString();
                }

                if (ch == '\\' && idx < text.Length)
                {
                    var esc = text[idx++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (idx + 4 <= text.Length
                                && int.TryParse(text.Substring(idx, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                            {
                                sb.Append((char)code);
                                idx += 4;
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static string ReadJsonScalar(string text, ref int idx)
        {
            if (idx < text.Length && text[idx] == '"')
            {
                return ReadJsonString(text, ref idx);
            }

            var start = idx;
            while (idx < text.Length && text[idx] != ',' && text[idx] != '}' && !char.IsWhiteSpace(text[idx]))
            {
                idx++;
            }

            var raw = text.Substring(start, idx - start).Trim();
            return string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase) ? string.Empty : raw;
        }
    }
}
