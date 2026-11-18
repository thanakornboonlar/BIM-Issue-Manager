using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    internal static class ManagedMediaFiles
    {
        internal static T Add<T>(string destination, Action<string> write, Func<T> register, Func<bool> referenced)
        {
            var marker = Marker(destination, ".bimadding");
            var stage = marker + ".tmp";
            if (File.Exists(destination)) throw new IOException("Media file already exists: " + destination);
            using (File.Open(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            try
            {
                write(stage);
                File.Move(stage, destination);
                return register();
            }
            finally
            {
                // A disconnect during COMMIT leaves the outcome unknown. Keep the marker
                // until SQLite can tell us whether the published file belongs to a row.
                File.Delete(stage);
                if (!referenced()) File.Delete(destination);
                File.Delete(marker);
            }
        }

        internal static void Recover(IssueDatabase database)
        {
            foreach (var category in new[] { "images", "files" })
            {
                var root = Path.Combine(database.ImageStorageDirectory, category);
                if (!Directory.Exists(root) || IsLink(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    if (IsLink(dir) || !Guid.TryParseExact(Path.GetFileName(dir), "D", out var issue)) continue;
                    foreach (var file in Directory.GetFiles(dir, ".bim-media-*.bim*"))
                    {
                        bool adding = file.EndsWith(".bimadding", StringComparison.Ordinal);
                        if (!adding && !file.EndsWith(".bimremoved", StringComparison.Ordinal)) continue;
                        var target = Path.Combine(dir, Path.GetFileNameWithoutExtension(file).Substring(".bim-media-".Length));
                        if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(target), "D", out _)) continue;
                        var relative = category + "/" + issue.ToString("D") + "/" + Path.GetFileName(target);
                        bool referenced = category == "images"
                            ? database.GetIssueImages(issue).Any(x => x.RelativePath == relative)
                            : database.GetIssueAttachments(issue).Any(x => x.RelativePath == relative);
                        if (adding)
                        {
                            File.Delete(file + ".tmp");
                            if (!referenced) File.Delete(target);
                        }
                        else if (referenced)
                        {
                            File.Move(file, target);
                            continue;
                        }
                        File.Delete(file);
                    }
                }
            }
        }

        private static string Marker(string path, string suffix) =>
            Path.Combine(Path.GetDirectoryName(path), ".bim-media-" + Path.GetFileName(path) + suffix);

        private static bool IsLink(string path) =>
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        // Rename before changing metadata so a locked file fails without removing its row.
        internal static void Remove(IEnumerable<string> paths, Action removeRows)
        {
            var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var temp = Marker(path, ".bimremoved");
                    try { File.Move(path, temp); }
                    catch (FileNotFoundException) { continue; }
                    catch (DirectoryNotFoundException) { continue; }
                    staged.Add(path, temp);
                }
                removeRows();
            }
            catch
            {
                foreach (var entry in staged) File.Move(entry.Value, entry.Key);
                throw;
            }
            foreach (var path in staged.Values) File.Delete(path);
        }
    }
}
