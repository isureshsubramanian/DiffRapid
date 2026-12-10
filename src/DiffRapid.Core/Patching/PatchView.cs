using System.Collections.Generic;
using System.Text;

namespace DiffRapid.Core.Patching;

/// <summary>
/// A patch file read for viewing, without any target files: each file's two sides rebuilt from the hunks alone
/// (context plus removed lines, and context plus added lines). Lines between hunks are not in a patch, so a gap
/// is marked with a line saying how many lines were left out when the hunk ranges show it.
/// </summary>
public sealed record PatchFileView(string DisplayPath, string Before, string After, int Added, int Removed, bool IsBinary);

/// <summary>Builds read-only views of a patch.</summary>
public static class PatchView
{
    /// <summary>
    /// Writes each text file's two sides under <c>before/</c> and <c>after/</c> in <paramref name="folder"/>, at the
    /// file's path from the patch, so two folders can be compared. Binary files are skipped; a path that is rooted,
    /// climbs out with "..", or repeats an earlier one is written under a safe, numbered name instead.
    /// </summary>
    public static PatchExport Export(IReadOnlyList<PatchFileView> views, string folder)
    {
        var before = System.IO.Path.Combine(folder, "before");
        var after = System.IO.Path.Combine(folder, "after");
        System.IO.Directory.CreateDirectory(before);
        System.IO.Directory.CreateDirectory(after);
        var used = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        var written = new List<string>();
        var utf8 = new UTF8Encoding(false);
        for (var i = 0; i < views.Count; i++)
        {
            if (views[i].IsBinary)
            {
                continue;
            }

            // A second file with the same path gets a numbered name; the number is raised until the name is free, so
            // an earlier file called "3-notes.txt" is never overwritten by the third "notes.txt".
            var relative = SafeRelativePath(views[i].DisplayPath, i + 1);
            for (var attempt = 0; !used.Add(relative); attempt++)
            {
                relative = $"{i + 1}{(attempt == 0 ? string.Empty : "-" + attempt)}-{SafeRelativePath(views[i].DisplayPath, i + 1)}";
            }

            foreach (var (root, text) in new[] { (before, views[i].Before), (after, views[i].After) })
            {
                var target = System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                RefuseLinks(root, target);
                System.IO.File.WriteAllText(target, text, utf8);
            }

            written.Add(relative);
        }

        return new PatchExport(before, after, written);
    }

    /// <summary>
    /// Writes one exported file below <paramref name="root"/> (UTF-8, no byte order mark), refusing to write through a
    /// link: the root, a folder between it and the file, or the file itself.
    /// </summary>
    /// <exception cref="System.IO.IOException">A link is in the way.</exception>
    public static void WriteExportFile(string root, string target, string text)
    {
        if (System.IO.Directory.Exists(root) && (System.IO.File.GetAttributes(root) & System.IO.FileAttributes.ReparsePoint) != 0)
        {
            throw new System.IO.IOException($"'{root}' is a link; the export does not write through links.");
        }

        RefuseLinks(root, target);
        System.IO.File.WriteAllText(target, text, new UTF8Encoding(false));
    }

    // A symbolic link or junction in the destination (a file, or a folder between the root and the file) would send
    // the write somewhere else, so the export stops instead of following it.
    private static void RefuseLinks(string root, string target)
    {
        for (var path = target; path.Length > root.Length; path = System.IO.Path.GetDirectoryName(path)!)
        {
            if ((System.IO.File.Exists(path) || System.IO.Directory.Exists(path))
                && (System.IO.File.GetAttributes(path) & System.IO.FileAttributes.ReparsePoint) != 0)
            {
                throw new System.IO.IOException($"'{path}' is a link; the export does not write through links.");
            }
        }
    }

    private static string SafeRelativePath(string path, int number)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(":", System.StringComparison.Ordinal))
            {
                continue;
            }

            var clean = new StringBuilder(part.Length);
            foreach (var c in part)
            {
                clean.Append(System.Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }

            parts.Add(clean.ToString().TrimEnd('.', ' '));
        }

        parts.RemoveAll(p => p.Length == 0);
        return parts.Count == 0 ? $"file-{number}.txt" : string.Join("/", parts);
    }

    /// <summary>One view per file in the patch, in patch order.</summary>
    public static IReadOnlyList<PatchFileView> Build(Patch patch)
    {
        var views = new List<PatchFileView>(patch.Files.Count);
        foreach (var file in patch.Files)
        {
            var before = new StringBuilder();
            var after = new StringBuilder();
            int added = 0, removed = 0, oldNext = 1, newNext = 1;
            foreach (var hunk in file.Hunks)
            {
                // Empty ranges start at the line before the change.
                var oldFirst = hunk.OldCount == 0 ? hunk.OldStart + 1 : hunk.OldStart;
                var newFirst = hunk.NewCount == 0 ? hunk.NewStart + 1 : hunk.NewStart;
                if (before.Length > 0 || after.Length > 0 || oldFirst > 1)
                {
                    var skippedOld = oldFirst - oldNext;
                    var skippedNew = newFirst - newNext;
                    if (skippedOld > 0 || skippedNew > 0)
                    {
                        // Both sides skip the same lines in a valid patch; the marker keeps the sides in step.
                        var marker = $"… {System.Math.Max(skippedOld, skippedNew)} unchanged lines not in the patch …\n";
                        before.Append(marker);
                        after.Append(marker);
                    }
                }

                foreach (var line in hunk.Lines)
                {
                    // A line the patch marks "No newline at end of file" keeps that, so a change that only adds the
                    // final newline still shows as a change.
                    var text = line.NoNewline ? line.Text : line.Text + "\n";
                    if (line.Kind != '+')
                    {
                        before.Append(text);
                    }

                    if (line.Kind != '-')
                    {
                        after.Append(text);
                    }

                    added += line.Kind == '+' ? 1 : 0;
                    removed += line.Kind == '-' ? 1 : 0;
                }

                oldNext = oldFirst + hunk.OldCount;
                newNext = newFirst + hunk.NewCount;
            }

            var path = file.NewPath ?? file.OldPath ?? "(unknown)";
            views.Add(new PatchFileView(path, before.ToString(), after.ToString(), added, removed, file.IsBinary));
        }

        return views;
    }
}

/// <summary>Where <see cref="PatchView.Export"/> wrote a patch's files.</summary>
/// <param name="BeforeFolder">Folder holding each file's before text.</param>
/// <param name="AfterFolder">Folder holding each file's after text.</param>
/// <param name="Files">Relative paths (forward slashes) written to both folders, in patch order.</param>
public sealed record PatchExport(string BeforeFolder, string AfterFolder, IReadOnlyList<string> Files);

