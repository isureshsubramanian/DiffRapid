namespace DiffRapid.Core.Output;

/// <summary>Which file a review comment is about.</summary>
public enum ReviewSide
{
    Left,
    Right,
}

/// <summary>A reviewer's note on one line (from 1) of one side; written after the differences in reports.</summary>
public sealed record ReviewComment(ReviewSide Side, int Line, string Text)
{
    /// <summary>Parses <c>l:12:text</c> or <c>r:12:text</c> (left or right file, line, note).</summary>
    public static bool TryParse(string value, out ReviewComment? comment)
    {
        comment = null;
        var parts = value.Split(new[] { ':' }, 3);
        if (parts.Length != 3 || parts[2].Trim().Length == 0 || !int.TryParse(parts[1], out var line) || line < 1)
        {
            return false;
        }

        ReviewSide side;
        switch (parts[0].Trim().ToLowerInvariant())
        {
            case "l" or "left":
                side = ReviewSide.Left;
                break;
            case "r" or "right":
                side = ReviewSide.Right;
                break;
            default:
                return false;
        }

        comment = new ReviewComment(side, line, parts[2].Trim());
        return true;
    }
}
