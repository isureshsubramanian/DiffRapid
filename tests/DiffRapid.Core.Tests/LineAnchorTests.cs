using DiffRapid.Core.Comparison;
using DiffRapid.Core.Text;

namespace DiffRapid.Core.Tests;

public class LineAnchorTests
{
    private static TextDiffResult Compare(string left, string right, params LineAnchor[] anchors) =>
        TextComparer.Compare(TextDocument.Parse(left), TextDocument.Parse(right), CompareOptions.Default with { Anchors = anchors });

    [Fact]
    public void Without_anchors_nothing_changes()
    {
        var plain = Compare("a\nb\nc\n", "a\nx\nc\n");
        var hunk = Assert.Single(plain.Hunks);
        Assert.Equal(new DiffHunk(1, 1, 1, 1), hunk);
    }

    [Fact]
    public void An_anchor_pairs_two_different_lines_that_the_algorithm_would_not()
    {
        // The only common line is "same"; without the anchor, "alpha" is removed (line 1) and "beta" added (line 3).
        var left = "alpha\nsame\n";
        var right = "same\nbeta\n";
        Assert.Equal(2, Compare(left, right).Hunks.Count);

        var anchored = Compare(left, right, new LineAnchor(0, 1));
        // alpha is paired with beta by the anchor. "same" is an addition before the pair and a removal after it; the
        // removal joins the pair's block, the addition stays apart so the pair is not shifted onto other lines.
        Assert.Equal(new[] { new DiffHunk(0, 0, 0, 1), new DiffHunk(0, 2, 1, 1) }, anchored.Hunks.ToArray());
    }

    [Fact]
    public void An_anchor_pair_is_not_merged_into_a_longer_block_that_would_misalign_it()
    {
        // Left "extra, old" and right "new", with old anchored to new: extra is a removal, old/new stay a pair.
        var result = Compare("extra\nold\n", "new\n", new LineAnchor(1, 0));
        Assert.Equal(new[] { new DiffHunk(0, 1, 0, 0), new DiffHunk(1, 1, 0, 1) }, result.Hunks.ToArray());
    }

    [Fact]
    public void Identical_anchored_lines_make_no_hunk_of_their_own()
    {
        var result = Compare("a\nb\nc\nd\n", "a\nb\nx\nd\n", new LineAnchor(1, 1));
        var hunk = Assert.Single(result.Hunks);
        Assert.Equal(new DiffHunk(2, 1, 2, 1), hunk);
    }

    [Fact]
    public void Hunks_touching_an_anchor_are_one_block()
    {
        var result = Compare("p\nq\nold\nr\n", "p\nq\nnew\nr\n", new LineAnchor(2, 2));
        var hunk = Assert.Single(result.Hunks);
        Assert.Equal(new DiffHunk(2, 1, 2, 1), hunk);
    }

    [Fact]
    public void The_stretches_between_anchors_are_compared_separately()
    {
        var left = "a\nSTART\nm\nn\nEND\nz\n";
        var right = "a\nSTART\nm\nEND\nz\nextra\n";
        var result = Compare(left, right, new LineAnchor(1, 1), new LineAnchor(4, 3));
        Assert.Contains(result.Hunks, h => h.Kind == DiffKind.Removed && h.LeftStart == 3);
        Assert.Contains(result.Hunks, h => h.Kind == DiffKind.Added && h.RightStart == 5);
        Assert.Equal(2, result.Hunks.Count);
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(0, 5)]
    [InlineData(-1, 0)]
    public void Anchors_outside_the_files_are_rejected(int left, int right)
    {
        Assert.Throws<ArgumentException>(() => Compare("a\nb\n", "a\nb\n", new LineAnchor(left, right)));
    }

    [Fact]
    public void Anchors_out_of_order_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => Compare("a\nb\nc\n", "a\nb\nc\n", new LineAnchor(1, 1), new LineAnchor(0, 2)));
        Assert.Throws<ArgumentException>(() => Compare("a\nb\nc\n", "a\nb\nc\n", new LineAnchor(0, 1), new LineAnchor(1, 1)));
    }
}
