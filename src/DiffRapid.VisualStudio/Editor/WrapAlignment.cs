using System;

namespace DiffRapid.VisualStudio.Editor;

/// <summary>
/// Keeps word-wrapped panes aligned (two for a file comparison, three source panes in a merge). Each aligned row is
/// as tall as the tallest of its sides, counted in visual (wrapped) lines. A pane reports how many visual lines each
/// of its source lines took once the editor has laid them out; the line transform then adds the missing height to the
/// shorter sides (a filler row is one line tall until the text beside it wraps). Rows not laid out yet count as one
/// line, and every change of a measurement leads to one more layout, after which the numbers stay put.
/// </summary>
internal sealed class WrapAlignment
{
    private readonly int[][] _sides;
    private readonly int _rows;
    private int[]? _prefix;

    public WrapAlignment(int rows, int sides = 2)
    {
        _rows = rows;
        _sides = new int[sides][];
        for (var i = 0; i < sides; i++)
        {
            _sides[i] = new int[rows];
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

        var tallest = 1;
        foreach (var side in _sides)
        {
            tallest = Math.Max(tallest, side[row]);
        }

        return tallest;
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
        _prefix = null;
        return true;
    }

    /// <summary>Two-pane form of <see cref="Record(int,int,int)"/>.</summary>
    public bool Record(bool isLeft, int row, int visualLines) => Record(isLeft ? 0 : 1, row, visualLines);

    /// <summary>Visual lines above <paramref name="row"/>: where the row starts, in line heights.</summary>
    public int RowStart(int row)
    {
        var prefix = Prefix();
        return prefix[Math.Max(0, Math.Min(row, Rows))];
    }

    /// <summary>The aligned row that contains a position <paramref name="y"/> line heights from the top.</summary>
    public int RowAt(double y)
    {
        var prefix = Prefix();
        int lo = 0, hi = Rows - 1;
        if (hi < 0)
        {
            return 0;
        }

        if (y <= 0)
        {
            return 0;
        }

        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (prefix[mid] <= y)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return lo;
    }

    /// <summary>A position in line heights turned into a possibly fractional row number, as the overview bar counts.</summary>
    public double ToRow(double y)
    {
        var row = RowAt(y);
        return row + (y - RowStart(row)) / Effective(row);
    }

    private int[] Prefix()
    {
        if (_prefix is { } cached)
        {
            return cached;
        }

        var prefix = new int[Rows + 1];
        for (var r = 0; r < Rows; r++)
        {
            prefix[r + 1] = prefix[r] + Effective(r);
        }

        _prefix = prefix;
        return prefix;
    }
}
