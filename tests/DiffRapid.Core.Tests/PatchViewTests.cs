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
