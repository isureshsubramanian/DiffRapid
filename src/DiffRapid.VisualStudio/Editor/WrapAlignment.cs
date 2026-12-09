using System;

namespace DiffRapid.VisualStudio.Editor;

/// <summary>
/// Keeps two word-wrapped panes aligned. Each aligned row is as tall as the taller of its two sides, counted in
/// visual (wrapped) lines. A pane reports how many visual lines each of its source lines took once the editor has
/// laid them out; the line transform then adds the missing height to the shorter side (a filler row is one line
/// tall until the other side's text beside it wraps). Rows not laid out yet count as one line, and every change of
/// a measurement leads to one more layout, after which the numbers stay put.
/// </summary>
internal sealed class WrapAlignment
{
    private readonly int[] _left;
    private readonly int[] _right;
    private int[]? _prefix;

    public WrapAlignment(int rows)
    {
        _left = new int[rows];
        _right = new int[rows];
    }

    public int Rows => _left.Length;

    /// <summary>Visual lines the pane's text on <paramref name="row"/> took, or 0 when it has not been measured.</summary>
    public int Measured(bool isLeft, int row) => row < 0 || row >= Rows ? 0 : (isLeft ? _left : _right)[row];

    /// <summary>Visual lines of the aligned row: the taller side, at least one.</summary>
    public int Effective(int row) =>
        row < 0 || row >= Rows ? 1 : Math.Max(1, Math.Max(_left[row], _right[row]));

    /// <summary>Records a measurement; true when it differs from the last one.</summary>
    public bool Record(bool isLeft, int row, int visualLines)
    {
        if (row < 0 || row >= Rows)
        {
            return false;
        }

        var side = isLeft ? _left : _right;
        if (side[row] == visualLines)
        {
            return false;
        }

        side[row] = visualLines;
        _prefix = null;
        return true;
    }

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
