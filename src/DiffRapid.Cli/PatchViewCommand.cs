using System;
using System.IO;
using System.Text;
using DiffRapid.Core.Patching;

namespace DiffRapid.Cli;

internal static partial class Program
{
    /// <summary>
    /// <c>patch-view &lt;patchfile&gt; [--export &lt;folder&gt;]</c>: lists the files a patch changes without touching any target.
    /// With --export, writes each file's two sides into the folder (<c>N.before.txt</c>, <c>N.after.txt</c>) so they
    /// can be opened in a comparison. Exit 0, or 2 on errors.
    /// </summary>
    private static int RunPatchView(ParsedArgs args)
    {
        if (args.Positionals.Count != 1)
        {
            throw new UsageException("patch-view needs exactly one patch file.");
        }

        var path = args.Positionals[0];
        if (!File.Exists(path))
        {
            throw new UsageException($"The patch file '{path}' does not exist.");
        }

        var views = PatchView.Build(Patch.Parse(File.ReadAllText(path)));
        var export = args.Value("export");
        if (export is not null)
        {
            Directory.CreateDirectory(export);
        }

        for (var i = 0; i < views.Count; i++)
        {
            var view = views[i];
            Console.Out.WriteLine(TerminalText.Escape(view.IsBinary
                ? $"{i + 1}. {view.DisplayPath}  (binary)"
                : $"{i + 1}. {view.DisplayPath}  +{view.Added} -{view.Removed}"));
            if (export is not null && !view.IsBinary)
            {
                File.WriteAllText(Path.Combine(export, $"{i + 1}.before.txt"), view.Before, Utf8NoBom);
                File.WriteAllText(Path.Combine(export, $"{i + 1}.after.txt"), view.After, Utf8NoBom);
            }
        }

        return ExitSame;
    }
}
