using DiffRapid.VisualStudio.Editor;

namespace DiffRapid.Core.Tests;

public class WrapAlignmentTests
{
    [Fact]
    public void Unmeasured_rows_are_one_line_tall()
    {
        var wrap = new WrapAlignment(3);
        Assert.Equal(1, wrap.Effective(0));
        Assert.Equal(0, wrap.Measured(true, 0));
        Assert.Equal(3, wrap.RowStart(3));
        Assert.Equal(1, wrap.RowStart(1));
    }

    [Fact]
    public void A_row_is_as_tall_as_its_taller_side()
    {
        var wrap = new WrapAlignment(3);
        Assert.True(wrap.Record(isLeft: true, row: 1, visualLines: 3));
        Assert.True(wrap.Record(isLeft: false, row: 1, visualLines: 2));
        Assert.Equal(3, wrap.Effective(1));
        Assert.Equal(1, wrap.Effective(0));
        Assert.Equal(new[] { 0, 1, 4, 5 }, Enumerable.Range(0, 4).Select(wrap.RowStart));
    }

    [Fact]
    public void Recording_the_same_value_again_changes_nothing()
    {
        var wrap = new WrapAlignment(2);
        Assert.True(wrap.Record(true, 0, 2));
        Assert.False(wrap.Record(true, 0, 2));
        Assert.False(wrap.Record(true, 5, 2));
        Assert.False(wrap.Record(true, -1, 2));
    }

    [Fact]
    public void A_position_maps_back_to_its_row()
    {
        var wrap = new WrapAlignment(3);
        wrap.Record(true, 1, 3);   // rows start at 0, 1, 4; end at 5
        Assert.Equal(0, wrap.RowAt(0));
        Assert.Equal(0, wrap.RowAt(0.9));
        Assert.Equal(1, wrap.RowAt(1));
        Assert.Equal(1, wrap.RowAt(3.9));
        Assert.Equal(2, wrap.RowAt(4));
        Assert.Equal(2, wrap.RowAt(99));
        Assert.Equal(0, wrap.RowAt(-3));
    }

    [Fact]
    public void ToRow_gives_a_fraction_inside_a_tall_row()
    {
        var wrap = new WrapAlignment(3);
        wrap.Record(false, 1, 2);   // row 1 spans y 1..3
        Assert.Equal(1.5, wrap.ToRow(2), 6);
        Assert.Equal(0.5, wrap.ToRow(0.5), 6);
        Assert.Equal(2.0, wrap.ToRow(3), 6);
    }

    [Fact]
    public void An_empty_alignment_is_safe()
    {
        var wrap = new WrapAlignment(0);
        Assert.Equal(0, wrap.RowAt(5));
        Assert.Equal(0, wrap.RowStart(2));
        Assert.Equal(1, wrap.Effective(0));
    }
}

public class WrapAlignmentThreeSideTests
{
    [Fact]
    public void A_row_is_as_tall_as_the_tallest_of_three_sides()
    {
        var wrap = new WrapAlignment(2, sides: 3);
        Assert.True(wrap.Record(0, 1, 2));
        Assert.True(wrap.Record(1, 1, 4));
        Assert.True(wrap.Record(2, 1, 3));
        Assert.Equal(4, wrap.Effective(1));
        Assert.Equal(4, wrap.Measured(1, 1));
        Assert.Equal(0, wrap.Measured(2, 0));
        Assert.Equal(new[] { 0, 1, 5 }, Enumerable.Range(0, 3).Select(wrap.RowStart));
    }
}

public class WrapAlignmentIndexTests
{
    [Fact]
    public void Row_starts_and_lookups_match_a_plain_sum_after_many_changes()
    {
        var rows = 1000;
        var alignment = new DiffRapid.VisualStudio.Editor.WrapAlignment(rows);
        var random = new Random(7);
        for (var i = 0; i < 3000; i++)
        {
            alignment.Record(random.Next(2), random.Next(rows), random.Next(0, 6));
        }

        var start = 0;
        for (var row = 0; row < rows; row++)
        {
            Assert.Equal(start, alignment.RowStart(row));
            Assert.Equal(row, alignment.RowAt(start + 0.25));
            start += alignment.Effective(row);
        }

        Assert.Equal(start, alignment.RowStart(rows));
    }
}
