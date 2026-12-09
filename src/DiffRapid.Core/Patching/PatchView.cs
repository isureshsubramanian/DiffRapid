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
                    var text = line.Text + "\n";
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
