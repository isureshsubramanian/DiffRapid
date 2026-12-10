using System;

namespace DiffRapid.VisualStudio.Editor;

/// <summary>
/// Keeps word-wrapped panes aligned (two for a file comparison, three source panes in a merge). Each aligned row is
/// as tall as the tallest of its sides, counted in visual (wrapped) lines. A pane reports how many visual lines each
/// of its source lines took once the editor has laid them out; the line transform then adds the missing height to the
/// shorter sides (a filler row is one line tall until the text beside it wraps). Rows not laid out yet count as one
/// line, and every change of a measurement leads to one more layout, after which the numbers stay put.
/// </summary>
/// <remarks>
/// The heights of the rows are kept in a Fenwick tree, so a measurement that changes costs O(log rows) and a row's start
/// or the row at a height is found in O(log rows): a layout that measures thousands of rows never rebuilds a table of
/// all of them.
/// </remarks>
internal sealed class WrapAlignment
{
    private readonly int[][] _sides;
    private readonly int _rows;
    private readonly int[] _height;
    private readonly long[] _tree;

    public WrapAlignment(int rows, int sides = 2)
    {
        _rows = rows;
        _sides = new int[sides][];
        for (var i = 0; i < sides; i++)
        {
            _sides[i] = new int[rows];
        }

        // Every row counts as one line until it is measured.
        _height = new int[rows];
        _tree = new long[rows + 1];
        for (var r = 0; r < rows; r++)
        {
            _height[r] = 1;
        }

        for (var i = 1; i <= rows; i++)
        {
            _tree[i] += 1;
            var parent = i + (i & -i);
            if (parent <= rows)
            {
                _tree[parent] += _tree[i];
            }
        }
    }

    public int Rows => _rows;

    /// <summary>Visual lines the pane's text on <paramref name="row"/> took, or 0 when it has not been measured.</summary>
    public int Measured(int side, int row) => row < 0 || row >= Rows ? 0 : _sides[side][row];

    /// <summary>Two-pane form: the left pane is side 0, the right side 1.</summary>
    public int Measured(bool isLeft, int row) => Measured(isLeft ? 0 : 1, row);

    /// <summary>Visual lines of the aligned row: the tallest side, at least one.</summary>
    public int Effective(int row)
    {
        if (row < 0 || row >= Rows)
        {
            return 1;
        }

        return _height[row];
    }

    /// <summary>Records a measurement; true when it differs from the last one.</summary>
    public bool Record(int side, int row, int visualLines)
    {
        if (row < 0 || row >= Rows)
        {
            return false;
        }

        var values = _sides[side];
        if (values[row] == visualLines)
        {
            return false;
        }

        values[row] = visualLines;
        var tallest = 1;
        foreach (var other in _sides)
        {
            tallest = Math.Max(tallest, other[row]);
        }

        var change = tallest - _height[row];
        if (change != 0)
        {
            _height[row] = tallest;
            for (var i = row + 1; i <= _rows; i += i & -i)
            {
                _tree[i] += change;
            }
        }

        return true;
    }

    /// <summary>Two-pane form of <see cref="Record(int,int,int)"/>.</summary>
    public bool Record(bool isLeft, int row, int visualLines) => Record(isLeft ? 0 : 1, row, visualLines);

    /// <summary>Visual lines above <paramref name="row"/>: where the row starts, in line heights.</summary>
    public int RowStart(int row)
    {
        var count = Math.Max(0, Math.Min(row, Rows));
        long sum = 0;
        for (var i = count; i > 0; i -= i & -i)
        {
            sum += _tree[i];
        }

        return (int)sum;
    }

    /// <summary>The aligned row that contains a position <paramref name="y"/> line heights from the top.</summary>
    public int RowAt(double y)
    {
        if (Rows == 0 || y <= 0)
        {
            return 0;
        }

        // The last row whose start is at or above y: descend the tree for the largest prefix whose sum is at most y.
        var position = 0;
        long remaining = (long)Math.Floor(y);
        var step = 1;
        while (step * 2 <= Rows)
        {
            step *= 2;
        }

        for (; step > 0; step /= 2)
        {
            var next = position + step;
            if (next <= Rows && _tree[next] <= remaining)
            {
                position = next;
                remaining -= _tree[next];
            }
        }

        // The first "position" rows end at or above y, so row "position" starts at or above it; clamped to the last row.
        return Math.Min(position, Rows - 1);
    }

    /// <summary>A position in line heights turned into a possibly fractional row number, as the overview bar counts.</summary>
    public double ToRow(double y)
    {
        var row = RowAt(y);
        return row + (y - RowStart(row)) / Effective(row);
    }
}
