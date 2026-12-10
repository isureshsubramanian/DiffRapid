using DiffRapid.Core.Patching;

namespace DiffRapid.Core.Tests;

public class PatchViewTests
{
    [Fact]
    public void Each_side_is_rebuilt_from_the_hunks_with_a_marker_for_gaps()
    {
        var patch = Patch.Parse("--- a/f.txt\n+++ b/f.txt\n@@ -1,2 +1,2 @@\n one\n-two\n+TWO\n@@ -10,2 +10,3 @@\n ten\n-eleven\n+ELEVEN\n+extra\n");
        var view = Assert.Single(PatchView.Build(patch));
        Assert.Equal("f.txt", view.DisplayPath);
        Assert.Equal(3, view.Added);
        Assert.Equal(2, view.Removed);
        Assert.Equal("one\ntwo\n… 7 unchanged lines not in the patch …\nten\neleven\n", view.Before);
        Assert.Equal("one\nTWO\n… 7 unchanged lines not in the patch …\nten\nELEVEN\nextra\n", view.After);
    }

    [Fact]
    public void An_added_file_has_an_empty_before_side()
    {
        var patch = Patch.Parse("--- /dev/null\n+++ b/new.txt\n@@ -0,0 +1,2 @@\n+a\n+b\n");
        var view = Assert.Single(PatchView.Build(patch));
        Assert.Equal("new.txt", view.DisplayPath);
        Assert.Equal(string.Empty, view.Before);
        Assert.Equal("a\nb\n", view.After);
    }

    [Fact]
    public void An_empty_patch_has_no_views()
    {
        Assert.Empty(PatchView.Build(Patch.Parse("")));
    }
}

public sealed class PatchViewExportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-pv-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void Both_sides_are_written_at_the_patch_paths_and_unsafe_paths_stay_inside()
    {
        var patch = Patch.Parse(
            "--- a/src/a.txt\n+++ b/src/a.txt\n@@ -1 +1 @@\n-x\n+y\n"
            + "--- a/../../evil.txt\n+++ b/../../evil.txt\n@@ -1 +1 @@\n-p\n+q\n"
            + "--- a/src/a.txt\n+++ b/src/a.txt\n@@ -1 +1 @@\n-m\n+n\n");
        var export = PatchView.Export(PatchView.Build(patch), _root);
        Assert.Equal(new[] { "src/a.txt", "evil.txt", "3-src/a.txt" }, export.Files);
        Assert.Equal("x\n", File.ReadAllText(Path.Combine(export.BeforeFolder, "src", "a.txt")));
        Assert.Equal("y\n", File.ReadAllText(Path.Combine(export.AfterFolder, "src", "a.txt")));
        Assert.Equal("q\n", File.ReadAllText(Path.Combine(export.AfterFolder, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "evil.txt")));
    }
}

public class PatchHeaderSafetyTests
{
    [Fact]
    public void An_unterminated_quoted_path_full_of_backslashes_is_parsed_quickly()
    {
        var header = "diff --git \"" + new string((char)92, 60) + "\n--- a/f.txt\n+++ b/f.txt\n@@ -1 +1 @@\n-a\n+b\n";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var patch = Patch.Parse(header);
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 3000, $"Parsing took {watch.ElapsedMilliseconds} ms");
        Assert.NotNull(patch);
    }
}

public class PatchViewFidelityTests
{
    [Fact]
    public void A_change_that_only_adds_the_final_newline_still_differs()
    {
        var patch = Patch.Parse("--- a/f.txt\n+++ b/f.txt\n@@ -1 +1 @@\n-hello\n\\ No newline at end of file\n+hello\n");
        var view = Assert.Single(PatchView.Build(patch));
        Assert.Equal("hello", view.Before);
        Assert.Equal("hello\n", view.After);
    }

    [Fact]
    public void Exported_files_with_clashing_names_never_overwrite_each_other()
    {
        var folder = Path.Combine(Path.GetTempPath(), "diffrapid-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var views = new[]
            {
                new PatchFileView("3-a.txt", "b0", "a0", 1, 1, false),
                new PatchFileView("a.txt", "b1", "a1", 1, 1, false),
                new PatchFileView("a.txt", "b2", "a2", 1, 1, false),
            };
            var export = PatchView.Export(views, folder);
            Assert.Equal(3, export.Files.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var texts = export.Files.Select(f => File.ReadAllText(Path.Combine(export.AfterFolder, f.Replace('/', Path.DirectorySeparatorChar)))).OrderBy(t => t).ToArray();
            Assert.Equal(new[] { "a0", "a1", "a2" }, texts);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
