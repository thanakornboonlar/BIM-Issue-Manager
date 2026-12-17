using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BIMIssueManager.AddIn.Domain;
using BIMIssueManager.AddIn.Infrastructure.SQLite;

namespace BIMIssueManager.AddIn.Infrastructure.Attachments
{
    internal sealed class IssueAttachmentService
    {
        public const long MaxAttachmentSizeBytes = 25L * 1024 * 1024;

        private static readonly HashSet<string> BlockedExtensions = new HashSet<string>(
            new[]
            {
                ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".vbe",
                ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp",
                ".scr", ".com", ".pif", ".hta", ".cpl", ".reg", ".dll",
                ".chm", ".lnk", ".iso", ".vhd", ".vhdx", ".jar", ".msc", ".url", ".scf"
            },
            StringComparer.OrdinalIgnoreCase);

        private readonly IssueDatabase _database;

        public IssueAttachmentService(IssueDatabase database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        public static bool IsExtensionAllowed(string filePathOrName)
        {
            if (string.IsNullOrWhiteSpace(filePathOrName))
            {
                return false;
            }

            var ext = Path.GetExtension(filePathOrName.Trim());
            return string.IsNullOrEmpty(ext) || !BlockedExtensions.Contains(ext);
        }

        public static void ValidateSourceFile(string sourceFilePath)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath))
            {
                throw new ArgumentException("A file path is required.", nameof(sourceFilePath));
            }

            if (!File.Exists(sourceFilePath))
            {
                throw new FileNotFoundException("The selected attachment file was not found.", sourceFilePath);
            }

            if (!IsExtensionAllowed(sourceFilePath))
            {
                var ext = Path.GetExtension(sourceFilePath);
                throw new InvalidDataException(
                    "Executable or script file types (" + ext + ") are blocked for security.");
            }

            var info = new FileInfo(sourceFilePath);
            if (info.Length > MaxAttachmentSizeBytes)
            {
                throw new InvalidDataException(
                    "Attachment files cannot exceed 25 MB.");
            }
        }

        public IList<IssueAttachment> GetAttachments(Guid issueId)
        {
            return _database.GetIssueAttachments(issueId);
        }

        public IDictionary<Guid, int> GetAttachmentCounts()
        {
            return _database.GetAttachmentCounts();
        }

        public IssueAttachment AddAttachment(Guid issueId, string sourceFilePath, Guid? importId = null)
        {
            if (issueId == Guid.Empty)
            {
                throw new ArgumentException("Issue ID is required.", nameof(issueId));
            }

            using var operation = _database.BeginWrite();
            if (importId.HasValue)
            {
                _database.HasMediaReference(false, issueId, importId.Value,
                    IssueDatabase.GetRelativeAttachmentPath(issueId, importId.Value, Path.GetExtension(sourceFilePath)));
                var existing = _database.GetIssueAttachments(issueId).SingleOrDefault(a => a.Id == importId.Value);
                if (existing != null)
                {
                    if (!File.Exists(GetAttachmentPath(existing))) throw new IOException("Committed attachment is missing.");
                    if (!string.Equals(existing.OriginalFileName, Path.GetFileName(sourceFilePath), StringComparison.Ordinal) ||
                        ContentIdentity.DigestFile(GetAttachmentPath(existing)) != ContentIdentity.DigestFile(sourceFilePath))
                        throw new InvalidDataException("Attachment identity conflict.");
                    return existing;
                }
            }
            ValidateSourceFile(sourceFilePath);

            var info = new FileInfo(sourceFilePath);
            var originalFileName = Path.GetFileName(info.FullName);
            var ext = Path.GetExtension(originalFileName) ?? string.Empty;
            var attachmentId = importId ?? Guid.NewGuid();
            var targetPath = GetAttachmentPath(issueId, attachmentId, ext);

            using var input = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var size = input.Length;
            if (size > MaxAttachmentSizeBytes) throw new InvalidDataException("Attachment exceeds 25 MB.");
            return MediaJournal.Add(_database, targetPath, stage =>
            {
                using var output = File.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                input.CopyTo(output);
                if (output.Length != size) throw new IOException("Attachment changed during copy.");
            }, () => _database.AddIssueAttachment(issueId, attachmentId, originalFileName, size));
        }

        public void RemoveAttachment(Guid issueId, IssueAttachment attachment)
        {
            if (attachment == null)
            {
                throw new ArgumentNullException(nameof(attachment));
            }

            if (attachment.IssueId != issueId)
            {
                throw new ArgumentException(
                    "The attachment does not belong to the selected issue.",
                    nameof(attachment));
            }

            using var operation = _database.BeginWrite();
            var path = GetAttachmentPath(attachment);
            MediaJournal.Remove(_database, new[] { path }, () => _database.DeleteIssueAttachment(issueId, attachment.Id));
        }

        public void OpenAttachment(IssueAttachment attachment)
        {
            var path = GetAttachmentPath(attachment);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "The attached file is missing from storage.",
                    path);
            }

            Process.Start(new ProcessStartInfo(CreatePreviewCopy(path, attachment.Id, attachment.OriginalFileName)) { UseShellExecute = true })?.Dispose();
        }

        internal static string CreatePreviewCopy(string sourcePath, Guid mediaId, string fileName)
        {
            var root = Path.Combine(Path.GetTempPath(), "BIMIssueManager_Preview");
            Directory.CreateDirectory(root);
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                try
                {
                    var name = Path.GetFileName(folder);
                    if (name.Length != 65 || name[32] != '-' ||
                        !Guid.TryParseExact(name.Substring(0, 32), "N", out _) ||
                        !Guid.TryParseExact(name.Substring(33), "N", out _) ||
                        (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                        Directory.GetLastWriteTimeUtc(folder) >= DateTime.UtcNow.AddDays(-2))
                        continue;

                    foreach (var file in Directory.EnumerateFiles(folder))
                    {
                        var attributes = File.GetAttributes(file);
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                        File.Delete(file);
                    }

                    Directory.Delete(folder);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            var safeName = Path.GetFileName(fileName);
            if (string.IsNullOrWhiteSpace(safeName) || safeName == "." || safeName == ".." ||
                safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                safeName = Path.GetFileName(sourcePath);

            var destination = Path.Combine(root, mediaId.ToString("N") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(destination);
            var preview = Path.Combine(destination, safeName);
            File.Copy(sourcePath, preview);
            File.SetAttributes(preview, File.GetAttributes(preview) | FileAttributes.ReadOnly);
            return preview;
        }

        public void ExportAttachmentAs(IssueAttachment attachment, string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(destinationPath))
            {
                throw new ArgumentException("Destination file path is required.", nameof(destinationPath));
            }

            var path = GetAttachmentPath(attachment);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "The attached file is missing from storage.",
                    path);
            }

            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(path, destinationPath, true);
        }

        internal bool ImportRemoteAttachmentBytes(IssueAttachment attachment, byte[] rawBytes)
        {
            if (attachment == null || rawBytes == null)
            {
                return false;
            }

            if (!IsExtensionAllowed(attachment.OriginalFileName) || rawBytes.LongLength > MaxAttachmentSizeBytes)
            {
                return false;
            }

            using var operation = _database.BeginWrite();
            var existing = _database.GetIssueAttachments(attachment.IssueId).FirstOrDefault(a => a.Id == attachment.Id);
            var targetPath = GetAttachmentPath(attachment);
            if (existing != null && File.Exists(targetPath))
            {
                return false;
            }

            if (existing != null)
            {
                MediaJournal.Add(_database, targetPath, stage => File.WriteAllBytes(stage, rawBytes), () => true);
                return false;
            }

            return MediaJournal.Add(
                _database,
                targetPath,
                stage => File.WriteAllBytes(stage, rawBytes),
                () => _database.ImportAttachmentFromSync(attachment));
        }

        public string GetAttachmentPath(IssueAttachment attachment)
        {
            if (attachment == null)
            {
                throw new ArgumentNullException(nameof(attachment));
            }

            var expected = IssueDatabase.GetRelativeAttachmentPath(
                attachment.IssueId,
                attachment.Id,
                attachment.FileExtension);
            if (!string.Equals(attachment.RelativePath, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The database contains an invalid attachment path.");
            }

            return GetAttachmentPath(attachment.IssueId, attachment.Id, attachment.FileExtension);
        }

        private string GetAttachmentPath(Guid issueId, Guid attachmentId, string fileExtension)
        {
            var ext = (fileExtension ?? string.Empty).Trim().ToLowerInvariant();
            if (ext.Length > 0 && !ext.StartsWith(".", StringComparison.Ordinal))
            {
                ext = "." + ext;
            }

            return Path.Combine(
                _database.ImageStorageDirectory,
                "files",
                issueId.ToString("D"),
                attachmentId.ToString("D") + ext);
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
