using System.Collections.Generic;
using System.Linq;

namespace DiffRapid.Semantic.Changes;

public enum ChangeStatus
{
    Unchanged,
    Added,
    Removed,
    Changed,
}

/// <summary>A change to the public API of a project, as read from its source.</summary>
/// <param name="Status">Added, removed or changed.</param>
/// <param name="IsBreaking">True when code that uses the old API may no longer compile.</param>
/// <param name="Name">The qualified name, for example <c>Demo.Shop.Apples()</c>.</param>
/// <param name="OldDeclaration">The declaration before; null when added.</param>
/// <param name="NewDeclaration">The declaration after; null when removed.</param>
/// <param name="File">The repository-relative file: after the change, or before it when removed.</param>
/// <param name="Line">The one-based line of the declaration in that file.</param>
public sealed record SourceApiChange(
    ChangeStatus Status,
    bool IsBreaking,
    string Name,
    string? OldDeclaration,
    string? NewDeclaration,
    string File,
    int Line);

/// <summary>A project of the repository, before or after the change.</summary>
/// <param name="Path">The repository-relative path of the project file.</param>
/// <param name="Name">The project file name without its extension.</param>
/// <param name="Status">Changed when its files, references, packages or public API differ.</param>
/// <param name="ChangedFiles">How many changed files belong to the project.</param>
/// <param name="ApiChanges">Public API changes of its C# files.</param>
public sealed record ProjectNode(
    string Path,
    string Name,
    ChangeStatus Status,
    int ChangedFiles,
    IReadOnlyList<SourceApiChange> ApiChanges)
{
    public int BreakingChanges => ApiChanges.Count(change => change.IsBreaking);
}

/// <summary>A file that differs between the two states.</summary>
/// <param name="Path">The repository-relative path.</param>
/// <param name="Status">Added, removed or changed.</param>
/// <param name="Project">The path of the project file that owns it; null when it belongs to no project.</param>
public sealed record ChangedFile(string Path, ChangeStatus Status, string? Project);

/// <summary>A project reference; <see cref="From"/> and <see cref="To"/> are project file paths.</summary>
public sealed record ProjectLink(string From, string To, ChangeStatus Status);

/// <summary>A package reference that was added, removed or moved to another version.</summary>
public sealed record PackageChange(string Project, string Package, ChangeStatus Status, string? OldVersion, string? NewVersion);

/// <summary>What changed between two states of a repository, by project.</summary>
/// <param name="From">The commit compared from.</param>
/// <param name="To">The commit compared to; null for the working tree.</param>
/// <param name="Projects">Every project of either side, ordered by path.</param>
/// <param name="Links">Project references of either side.</param>
/// <param name="Packages">Package references that differ.</param>
/// <param name="ChangedFiles">How many files changed, including those outside any project.</param>
/// <param name="Files">Every changed file, ordered by path.</param>
/// <param name="Notes">Things that were skipped or could not be read.</param>
public sealed record ChangeMapResult(
    string From,
    string? To,
    IReadOnlyList<ProjectNode> Projects,
    IReadOnlyList<ProjectLink> Links,
    IReadOnlyList<PackageChange> Packages,
    int ChangedFiles,
    IReadOnlyList<ChangedFile> Files,
    IReadOnlyList<string> Notes);
