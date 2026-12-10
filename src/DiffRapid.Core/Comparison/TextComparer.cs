using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using DiffRapid.Core.Algorithms;
using DiffRapid.Core.Text;

namespace DiffRapid.Core.Comparison;

/// <summary>Compares two text documents line by line.</summary>
public static class TextComparer
{
    public static TextDiffResult Compare(
        TextDocument left,
        TextDocument right,
        CompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (left is null)
        {
            throw new ArgumentNullException(nameof(left));
        }

        if (right is null)
        {
            throw new ArgumentNullException(nameof(right));
        }

        options ??= CompareOptions.Default;
        cancellationToken.ThrowIfCancellationRequested();

        var normalizer = new LineNormalizer(options);
        var lineFilters = options.LineFilters.Where(f => f.Enabled).Select(f => FilterRegex.Create(f.Pattern)).ToArray();
        var leftKeys = normalizer.ToKeys(left, cancellationToken);
        var rightKeys = normalizer.ToKeys(right, cancellationToken);

        var hunks = options.Anchors.Count == 0
            ? ComputeHunks(leftKeys, rightKeys, options.Algorithm, cancellationToken)
            : ComputeAnchoredHunks(leftKeys, rightKeys, options.Anchors, options.Algorithm, cancellationToken);

        if (options.IgnoreBlankLines)
        {
            hunks = ClassifyBlankLineHunks(hunks, left, right);
        }

        if (lineFilters.Length > 0)
        {
            hunks = hunks.Select(hunk =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return AllFiltered(lineFilters, left, hunk.LeftStart, hunk.LeftEnd) && AllFiltered(lineFilters, right, hunk.RightStart, hunk.RightEnd)
                    ? hunk with { Significance = DiffSignificance.Ignored }
                    : hunk;
            }).ToList();
        }

        IReadOnlyList<MovedBlock> moved = options.DetectMovedBlocks
            ? MovedBlockDetector.Detect(hunks, left, leftKeys, rightKeys, cancellationToken)
            : Array.Empty<MovedBlock>();

        return new TextDiffResult(left, right, options, hunks, moved);
    }

    /// <summary>Runs an algorithm over key sequences and groups the changed elements into hunks.</summary>
    public static List<DiffHunk> ComputeHunks(int[] a, int[] b, DiffAlgorithmKind algorithm, CancellationToken cancellationToken)
    {
        var changedA = new bool[a.Length];
        var changedB = new bool[b.Length];
        DiffAlgorithms.Create(algorithm).Compare(a, b, changedA, changedB, cancellationToken);
        return BuildHunks(changedA, changedB);
    }

    // Compares the stretches between anchors on their own and pairs each anchor's two lines (a one-line hunk when
    // they differ); hunks that touch across an anchor are joined so a change next to an anchor stays one block.
    private static List<DiffHunk> ComputeAnchoredHunks(
        int[] leftKeys, int[] rightKeys, IReadOnlyList<LineAnchor> anchors, DiffAlgorithmKind algorithm, CancellationToken cancellationToken)
    {
        var previous = new LineAnchor(-1, -1);
        foreach (var anchor in anchors)
        {
            if (anchor.LeftLine <= previous.LeftLine || anchor.RightLine <= previous.RightLine
                || anchor.LeftLine >= leftKeys.Length || anchor.RightLine >= rightKeys.Length)
            {
                throw new ArgumentException(
                    $"The alignment of line {anchor.LeftLine + 1} with line {anchor.RightLine + 1} is out of order or outside the files.", nameof(anchors));
            }

            previous = anchor;
        }

        var hunks = new List<DiffHunk>();
        int leftStart = 0, rightStart = 0;
        void Segment(int leftEnd, int rightEnd)
        {
            var a = new int[leftEnd - leftStart];
            var b = new int[rightEnd - rightStart];
            Array.Copy(leftKeys, leftStart, a, 0, a.Length);
            Array.Copy(rightKeys, rightStart, b, 0, b.Length);
            foreach (var hunk in ComputeHunks(a, b, algorithm, cancellationToken))
            {
                Add(new DiffHunk(hunk.LeftStart + leftStart, hunk.LeftCount, hunk.RightStart + rightStart, hunk.RightCount));
            }
        }

        void Add(DiffHunk hunk, bool anchorPair = false)
        {
            // Lines of a hunk pair up by position, so an anchor pair joins the hunk before it only when that hunk has
            // as many lines on each side; otherwise the join would pair the anchor line with some other line.
            if (hunks.Count > 0 && hunks[hunks.Count - 1] is { } last && last.LeftEnd == hunk.LeftStart && last.RightEnd == hunk.RightStart
                && (!anchorPair || last.LeftCount == last.RightCount))
            {
                hunks[hunks.Count - 1] = new DiffHunk(last.LeftStart, last.LeftCount + hunk.LeftCount, last.RightStart, last.RightCount + hunk.RightCount);
            }
            else
            {
                hunks.Add(hunk);
            }
        }

        foreach (var anchor in anchors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Segment(anchor.LeftLine, anchor.RightLine);
            if (leftKeys[anchor.LeftLine] != rightKeys[anchor.RightLine])
            {
                Add(new DiffHunk(anchor.LeftLine, 1, anchor.RightLine, 1), anchorPair: true);
            }

            leftStart = anchor.LeftLine + 1;
            rightStart = anchor.RightLine + 1;
        }

        Segment(leftKeys.Length, rightKeys.Length);
        return hunks;
    }

    internal static List<DiffHunk> BuildHunks(bool[] changedA, bool[] changedB)
    {
        var hunks = new List<DiffHunk>();
        int i = 0, j = 0;
        while (i < changedA.Length || j < changedB.Length)
        {
            if (i < changedA.Length && j < changedB.Length && !changedA[i] && !changedB[j])
            {
                i++;
                j++;
                continue;
            }

            int startA = i, startB = j;
            while (i < changedA.Length && changedA[i])
            {
                i++;
            }

            while (j < changedB.Length && changedB[j])
            {
                j++;
            }

            if (i == startA && j == startB)
            {
                // Unmatched tail on one side only; cannot happen with a consistent algorithm.
                throw new InvalidOperationException("Diff algorithm produced an inconsistent edit script.");
            }

            hunks.Add(new DiffHunk(startA, i - startA, startB, j - startB));
        }

        return hunks;
    }

    private static bool AllFiltered(Regex[] filters, TextDocument document, int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            var matched = false;
            foreach (var filter in filters)
            {
                try
                {
                    matched = filter.IsMatch(document[i].Content);
                }
                catch (RegexMatchTimeoutException)
                {
                    throw FilterRegex.MatchTimedOut(filter.ToString());
                }

                if (matched)
                {
                    break;
                }
            }

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    private static List<DiffHunk> ClassifyBlankLineHunks(List<DiffHunk> hunks, TextDocument left, TextDocument right)
    {
        var result = new List<DiffHunk>(hunks.Count);
        foreach (var hunk in hunks)
        {
            var allBlank = true;
            for (var i = hunk.LeftStart; i < hunk.LeftEnd && allBlank; i++)
            {
                allBlank = LineNormalizer.IsBlank(left[i].Content);
            }

            for (var j = hunk.RightStart; j < hunk.RightEnd && allBlank; j++)
            {
                allBlank = LineNormalizer.IsBlank(right[j].Content);
            }

            result.Add(allBlank ? hunk with { Significance = DiffSignificance.Ignored } : hunk);
        }

        return result;
    }
}
