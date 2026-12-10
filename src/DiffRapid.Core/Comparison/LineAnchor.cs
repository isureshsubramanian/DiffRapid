namespace DiffRapid.Core.Comparison;

/// <summary>
/// Two lines the user says belong together, one on each side (zero-based). The comparison matches them with each other
/// whatever the algorithm would do, and compares the lines between two anchors separately.
/// </summary>
public readonly record struct LineAnchor(int LeftLine, int RightLine);
