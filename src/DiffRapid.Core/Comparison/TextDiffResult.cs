using System.Collections.Generic;
using System.Linq;
using DiffRapid.Core.Text;

namespace DiffRapid.Core.Comparison;

/// <summary>The outcome of comparing two text documents.</summary>
public sealed class TextDiffResult
{
    public TextDiffResult(
        TextDocument left,
        TextDocument right,
        CompareOptions options,
        IReadOnlyList<DiffHunk> hunks,
        IReadOnlyList<MovedBlock> movedBlocks)
    {
        Left = left;
        Right = right;
        Options = options;
        Hunks = hunks;
        MovedBlocks = movedBlocks;
    }

    public TextDocument Left { get; }

    public TextDocument Right { get; }

    public CompareOptions Options { get; }

    /// <summary>All differing blocks in document order, including ignored ones.</summary>
    public IReadOnlyList<DiffHunk> Hunks { get; }

    public IReadOnlyList<MovedBlock> MovedBlocks { get; }

    private RefactoringReport? _refactorings;

    /// <summary>
    /// Renames and moves found in this comparison, computed on first use so a plain comparison pays nothing for it.
    /// See <see cref="RefactoringDetector"/>.
    /// </summary>
    public RefactoringReport Refactorings => _refactorings ??= RefactoringDetector.Detect(this);

    /// <summary>The same as <see cref="Refactorings"/>, but the search stops when <paramref name="cancellationToken"/> is cancelled (nothing is kept then).</summary>
    public RefactoringReport GetRefactorings(System.Threading.CancellationToken cancellationToken) =>
        _refactorings ??= RefactoringDetector.Detect(this, cancellationToken);

    public IEnumerable<DiffHunk> ImportantHunks => Hunks.Where(h => h.Significance == DiffSignificance.Important);

    public int DifferenceCount => ImportantHunks.Count();

    /// <summary>True when there is no important difference.</summary>
    public bool AreEqual => !ImportantHunks.Any();
}
