namespace DiffRapid.Core.Merge;

/// <summary>
/// A language-aware way to settle one conflict block that line-based rules cannot. The engine hands it the three
/// versions of the block's text; it returns the merged text, or null to leave the conflict alone.
/// </summary>
public interface IStructuralConflictResolver
{
    /// <summary>Merges one conflict block, or returns null when it cannot do so safely.</summary>
    /// <param name="baseText">The common ancestor's lines (empty when the block had no base text).</param>
    /// <param name="leftText">The left side's lines.</param>
    /// <param name="rightText">The right side's lines.</param>
    string? TryResolve(string baseText, string leftText, string rightText);
}
