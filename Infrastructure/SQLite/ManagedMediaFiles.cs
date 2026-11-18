using System;
using System.IO;
using System.Linq;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    internal static class ManagedMediaFiles
    {
        // Compatibility with markers left by phase 2 writers.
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

        private static bool IsLink(string path) =>
            (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    }
}
