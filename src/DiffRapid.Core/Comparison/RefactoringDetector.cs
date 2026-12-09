using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace DiffRapid.Core.Comparison;

/// <summary>The kind of mechanical change a <see cref="RefactoringGroup"/> describes.</summary>
public enum RefactoringKind
{
    /// <summary>One identifier replaced by another on several lines, with nothing else changed on them.</summary>
    Rename,

    /// <summary>A block of lines removed in one place and inserted unchanged in another.</summary>
    Move,
}

/// <summary>A set of differences that are one mechanical change, such as a rename applied in many places.</summary>
/// <param name="Kind">What kind of change this is.</param>
/// <param name="Summary">A one-line description, for example <c>Renamed 'count' to 'total' (4 lines)</c>.</param>
/// <param name="Hunks">Indexes into <see cref="TextDiffResult.Hunks"/> of the hunks the change touches, ascending.</param>
/// <param name="LineCount">Lines changed (rename) or moved (move).</param>
public sealed record RefactoringGroup(RefactoringKind Kind, string Summary, IReadOnlyList<int> Hunks, int LineCount)
{
    /// <summary>For a rename, the identifier on the left.</summary>
    public string? OldName { get; init; }

    /// <summary>For a rename, the identifier on the right.</summary>
    public string? NewName { get; init; }

    /// <summary>For a move, the zero-based line the block starts at on the left.</summary>
    public int? LeftStart { get; init; }

    /// <summary>For a move, the zero-based line the block starts at on the right.</summary>
    public int? RightStart { get; init; }
}

/// <summary>The refactorings found in a comparison.</summary>
/// <param name="Groups">Renames first (most lines first), then moves in document order.</param>
/// <param name="MechanicalHunks">Hunks that consist only of renames found in <paramref name="Groups"/>; ascending.</param>
public sealed record RefactoringReport(IReadOnlyList<RefactoringGroup> Groups, IReadOnlyList<int> MechanicalHunks)
{
    public static readonly RefactoringReport Empty = new(Array.Empty<RefactoringGroup>(), Array.Empty<int>());
}

/// <summary>
/// Groups related differences: an identifier renamed on several lines is one change, and a moved block is one change.
/// A rename needs the same old-to-new substitution on at least <see cref="MinRenameLines"/> lines, and every line of
/// a hunk must be explained by substitutions for the hunk to count; a hunk with any other edit is left alone.
/// </summary>
public static class RefactoringDetector
{
    /// <summary>A rename must be seen on at least this many lines to be reported.</summary>
    public const int MinRenameLines = 2;

    /// <summary>Hunks with more changed line pairs than this in total are not examined, which keeps huge diffs cheap.</summary>
    public const int MaxExaminedLines = 50_000;

    private const int MaxLineLength = 4_000;

    private const int MaxNameInSummary = 80;

    // A summary is one line; a very long identifier would otherwise make it as long as the identifier.
    private static string Shorten(string name) =>
        name.Length <= MaxNameInSummary ? name : name.Substring(0, MaxNameInSummary) + "…";

    public static RefactoringReport Detect(TextDiffResult result, CancellationToken cancellationToken = default)
    {
        if (result is null)
        {
            throw new ArgumentNullException(nameof(result));
        }

        var groups = new List<RefactoringGroup>();
        var mechanical = new List<int>();
        DetectRenames(result, groups, mechanical, cancellationToken);
        var ordered = groups.OrderByDescending(g => g.LineCount).ThenBy(g => g.OldName, StringComparer.Ordinal).ToList();
        groups.Clear();
        groups.AddRange(ordered);
        DetectMoves(result, groups);
        return groups.Count == 0 ? RefactoringReport.Empty : new RefactoringReport(groups, mechanical);
    }

    private static void DetectRenames(TextDiffResult result, List<RefactoringGroup> groups, List<int> mechanical, CancellationToken cancellationToken)
    {
        var examined = 0;
        foreach (var hunk in result.Hunks)
        {
            if (hunk.Significance == DiffSignificance.Important && hunk.LeftCount == hunk.RightCount)
            {
                examined += hunk.LeftCount;
            }
        }

        if (examined > MaxExaminedLines)
        {
            return;
        }

        // For each qualifying hunk: the substitutions on its lines. A pair is (old, new).
        var perHunk = new Dictionary<int, List<(string Old, string New)>>();
        for (var h = 0; h < result.Hunks.Count; h++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hunk = result.Hunks[h];
            if (hunk.Significance != DiffSignificance.Important || hunk.LeftCount != hunk.RightCount || hunk.LeftCount == 0)
            {
                continue;
            }

            var pairs = new List<(string, string)>();
            var qualifies = true;
            for (var k = 0; k < hunk.LeftCount && qualifies; k++)
            {
                var substitutions = Substitutions(result.Left[hunk.LeftStart + k].Content, result.Right[hunk.RightStart + k].Content);
                if (substitutions is null)
                {
                    qualifies = false;
                    break;
                }

                pairs.AddRange(substitutions);
            }

            if (qualifies && pairs.Count > 0)
            {
                perHunk.Add(h, pairs);
            }
        }

        var lineCounts = perHunk.Values.SelectMany(p => p).GroupBy(p => p).ToDictionary(g => g.Key, g => g.Count());
        var accepted = new HashSet<(string, string)>(lineCounts.Where(kv => kv.Value >= MinRenameLines).Select(kv => kv.Key));
        // One pass: which hunks each substitution occurs in (hunk numbers come out ascending).
        var hunksByPair = new Dictionary<(string, string), List<int>>();
        foreach (var entry in perHunk.OrderBy(kv => kv.Key))
        {
            foreach (var pair in entry.Value.Distinct())
            {
                if (!hunksByPair.TryGetValue(pair, out var list))
                {
                    hunksByPair[pair] = list = new List<int>();
                }

                list.Add(entry.Key);
            }
        }

        foreach (var pair in accepted.OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hunks = hunksByPair[pair];
            var lines = lineCounts[pair];
            groups.Add(new RefactoringGroup(
                RefactoringKind.Rename,
                string.Format(CultureInfo.InvariantCulture, "Renamed '{0}' to '{1}' ({2} {3})", Shorten(pair.Item1), Shorten(pair.Item2), lines, lines == 1 ? "line" : "lines"),
                hunks.ToList(),
                lines)
            {
                OldName = pair.Item1,
                NewName = pair.Item2,
            });
        }

        foreach (var entry in perHunk.OrderBy(kv => kv.Key))
        {
            if (entry.Value.All(accepted.Contains))
            {
                mechanical.Add(entry.Key);
            }
        }
    }

    private static int HunkContaining(IReadOnlyList<DiffHunk> hunks, int line, bool leftSide)
    {
        int low = 0, high = hunks.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var start = leftSide ? hunks[middle].LeftStart : hunks[middle].RightStart;
            var end = leftSide ? hunks[middle].LeftEnd : hunks[middle].RightEnd;
            if (line < start)
            {
                high = middle - 1;
            }
            else if (line >= end)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }

    private static void DetectMoves(TextDiffResult result, List<RefactoringGroup> groups)
    {
        foreach (var move in result.MovedBlocks)
        {
            var hunks = new SortedSet<int>();
            // Hunks are in document order on both sides, so each side's hunk is found by bisection.
            var left = HunkContaining(result.Hunks, move.LeftStart, leftSide: true);
            var right = HunkContaining(result.Hunks, move.RightStart, leftSide: false);
            if (left >= 0)
            {
                hunks.Add(left);
            }

            if (right >= 0)
            {
                hunks.Add(right);
            }


            groups.Add(new RefactoringGroup(
                RefactoringKind.Move,
                string.Format(
                    CultureInfo.InvariantCulture, "Moved {0} {1} from line {2} to line {3}",
                    move.LineCount, move.LineCount == 1 ? "line" : "lines", move.LeftStart + 1, move.RightStart + 1),
                hunks.ToList(),
                move.LineCount)
            {
                LeftStart = move.LeftStart,
                RightStart = move.RightStart,
            });
        }
    }

    /// <summary>
    /// The identifier substitutions that turn <paramref name="left"/> into <paramref name="right"/>, or null when the
    /// lines differ in anything else (or one old name maps to two new ones). Lines must be tokenised identically.
    /// </summary>
    private static List<(string, string)>? Substitutions(string left, string right)
    {
        if (left.Length > MaxLineLength || right.Length > MaxLineLength)
        {
            return null;
        }

        var a = Tokenize(left);
        var b = Tokenize(right);
        if (a.Count != b.Count)
        {
            return null;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var pairs = new List<(string, string)>();
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Text == b[i].Text)
            {
                continue;
            }

            if (!a[i].IsIdentifier || !b[i].IsIdentifier)
            {
                return null;
            }

            if (map.TryGetValue(a[i].Text, out var seen))
            {
                if (seen != b[i].Text)
                {
                    return null;
                }

                continue;
            }

            map.Add(a[i].Text, b[i].Text);
            pairs.Add((a[i].Text, b[i].Text));
        }

        return pairs.Count == 0 ? null : pairs;
    }

    private readonly record struct Token(string Text, bool IsIdentifier);

    // Identifiers (letters, digits and underscore, not starting with a digit), runs of other characters between them.
    private static List<Token> Tokenize(string line)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < line.Length)
        {
            var start = i;
            if (IsIdentifierStart(line[i]))
            {
                while (i < line.Length && IsIdentifierPart(line[i]))
                {
                    i++;
                }

                tokens.Add(new Token(line.Substring(start, i - start), true));
            }
            else
            {
                while (i < line.Length && !IsIdentifierStart(line[i]))
                {
                    // A digit run belongs to no identifier unless it follows a letter, which the branch above takes.
                    i++;
                }

                tokens.Add(new Token(line.Substring(start, i - start), false));
            }
        }

        return tokens;
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';
}
