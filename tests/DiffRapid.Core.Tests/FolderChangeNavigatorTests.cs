using DiffRapid.Core.Folders;

namespace DiffRapid.Core.Tests;

public class FolderChangeNavigatorTests
{
    private static FolderCompareItem Item(string path, FolderCompareStatus status, FolderItemKind kind = FolderItemKind.File) =>
        new(path, kind, status, new FileMeta(1, default, default, true), new FileMeta(1, default, default, true), null, null,
            System.Array.Empty<FolderCompareItem>());

    private static readonly FolderCompareItem[] Items =
    {
        Item("src", FolderCompareStatus.Different, FolderItemKind.Folder),     // 0: a folder is never a target
        Item("src/a.cs", FolderCompareStatus.Identical),                       // 1
        Item("src/b.cs", FolderCompareStatus.Different),                       // 2
        Item("src/c.cs", FolderCompareStatus.Identical),                       // 3
        Item("src/d.cs", FolderCompareStatus.LeftOnly),                        // 4
        Item("src/e.cs", FolderCompareStatus.Skipped),                         // 5
    };

    [Fact]
    public void Forward_finds_the_next_changed_file()
    {
        Assert.Equal(2, FolderChangeNavigator.Find(Items, 0, +1));
        Assert.Equal(4, FolderChangeNavigator.Find(Items, 2, +1));
    }

    [Fact]
    public void Backward_finds_the_previous_changed_file()
    {
        Assert.Equal(2, FolderChangeNavigator.Find(Items, 4, -1));
    }

    [Fact]
    public void It_wraps_round_the_ends_unless_told_not_to()
    {
        Assert.Equal(2, FolderChangeNavigator.Find(Items, 4, +1));
        Assert.Equal(4, FolderChangeNavigator.Find(Items, 2, -1));
        Assert.Equal(-1, FolderChangeNavigator.Find(Items, 4, +1, wrap: false));
        Assert.Equal(-1, FolderChangeNavigator.Find(Items, 2, -1, wrap: false));
    }

    [Fact]
    public void Nothing_selected_starts_from_the_matching_end()
    {
        Assert.Equal(2, FolderChangeNavigator.Find(Items, -1, +1));
        Assert.Equal(4, FolderChangeNavigator.Find(Items, -1, -1));
    }

    [Fact]
    public void A_single_changed_file_is_found_again_only_after_a_wrap()
    {
        var one = new[] { Item("x", FolderCompareStatus.Different) };
        Assert.Equal(0, FolderChangeNavigator.Find(one, 0, +1));
        Assert.Equal(-1, FolderChangeNavigator.Find(one, 0, +1, wrap: false));
    }

    [Fact]
    public void No_changed_files_gives_minus_one()
    {
        var same = new[] { Item("x", FolderCompareStatus.Identical), Item("y", FolderCompareStatus.Skipped) };
        Assert.Equal(-1, FolderChangeNavigator.Find(same, 0, +1));
        Assert.Equal(-1, FolderChangeNavigator.Find(System.Array.Empty<FolderCompareItem>(), -1, +1));
    }

    [Fact]
    public void Direction_zero_is_rejected()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => FolderChangeNavigator.Find(Items, 0, 0));
    }
}
