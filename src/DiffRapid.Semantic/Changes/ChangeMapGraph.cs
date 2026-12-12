using System;
using System.Collections.Generic;
using System.Linq;

namespace DiffRapid.Semantic.Changes;

/// <summary>A box of the diagram: a project, or a package that changed.</summary>
/// <param name="Id">The project file path, or <c>package:Name</c>.</param>
/// <param name="Title">The name shown.</param>
/// <param name="IsPackage">True for a package.</param>
/// <param name="Status">What happened to it.</param>
/// <param name="Row">The zero-based row, top first.</param>
/// <param name="Column">The zero-based position in its row.</param>
public sealed record MapBox(string Id, string Title, bool IsPackage, ChangeStatus Status, int Row, int Column);

/// <summary>An arrow from a project to a project or package it depends on.</summary>
public sealed record MapArrow(string From, string To, ChangeStatus Status);

/// <summary>Where the boxes of a change map go: dependents above what they depend on.</summary>
/// <param name="Boxes">Ordered by row, then column.</param>
/// <param name="Arrows">Arrows between boxes that are shown.</param>
/// <param name="Hidden">How many projects and packages were left out.</param>
public sealed record ChangeMapGraph(IReadOnlyList<MapBox> Boxes, IReadOnlyList<MapArrow> Arrows, int Hidden)
{
    private const string PackagePrefix = "package:";

    /// <summary>The id of the box for changed files that belong to no project, such as the README.</summary>
    public const string OtherId = "other:files";

    /// <summary>The id of the box of a package.</summary>
    public static string PackageId(string name) => PackagePrefix + name;

    /// <summary>Arranges a change map in rows.</summary>
    /// <param name="map">The map to draw.</param>
    /// <param name="onlyNearChanges">Leaves out unchanged projects that have no direct reference to or from a change.</param>
    /// <param name="maxBoxes">The most boxes to place; changes are kept first.</param>
    /// <param name="maxColumns">The most boxes in a row; a wider level continues on the next row.</param>
    /// <param name="onlyIds">When given, only the boxes with these ids (project paths, package ids, <see cref="OtherId"/>) are placed.</param>
    public static ChangeMapGraph Arrange(
        ChangeMapResult map,
        bool onlyNearChanges = false,
        int maxBoxes = 100,
        int maxColumns = 5,
        IReadOnlyCollection<string>? onlyIds = null)
    {
        if (map is null)
        {
            throw new ArgumentNullException(nameof(map));
        }

        var wanted = onlyIds is null ? null : new HashSet<string>(onlyIds, StringComparer.OrdinalIgnoreCase);
        var projects = map.Projects.ToDictionary(project => project.Path, StringComparer.Ordinal);
        var changed = new HashSet<string>(
            map.Projects.Where(project => project.Status != ChangeStatus.Unchanged).Select(project => project.Path),
            StringComparer.Ordinal);
        var near = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in map.Links)
        {
            if (changed.Contains(link.From))
            {
                near.Add(link.To);
            }

            if (changed.Contains(link.To))
            {
                near.Add(link.From);
            }
        }

        var packages = map.Packages
            .GroupBy(change => change.Package, StringComparer.OrdinalIgnoreCase)
            .Select(group => (
                Id: PackagePrefix + group.Key,
                Title: group.Key,
                IsPackage: true,
                Status: group.Select(change => change.Status).Distinct().Count() == 1 ? group.First().Status : ChangeStatus.Changed,
                Rank: 1))
            .ToList();

        // Rank decides what stays when there is not room: breaking, changed, neighbours, the rest.
        var candidates = map.Projects
            .Select(project => (
                Id: project.Path,
                Title: project.Name,
                IsPackage: false,
                project.Status,
                Rank: project.BreakingChanges > 0 ? 0 : changed.Contains(project.Path) ? 1 : near.Contains(project.Path) ? 2 : 3))
            .Concat(packages)
            .ToList();
        var kept = candidates
            .Where(box => !onlyNearChanges || box.Rank < 3)
            .Where(box => wanted is null || wanted.Contains(box.Id))
            .OrderBy(box => box.Rank)
            .ThenBy(box => box.Title, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, maxBoxes))
            .ToDictionary(box => box.Id, StringComparer.Ordinal);

        var arrows = map.Links
            .Select(link => new MapArrow(link.From, link.To, link.Status))
            .Concat(map.Packages
                .Where(change => projects.ContainsKey(change.Project))
                .Select(change => new MapArrow(
                    change.Project,
                    packages.First(package => string.Equals(package.Title, change.Package, StringComparison.OrdinalIgnoreCase)).Id,
                    change.Status)))
            .Where(arrow => arrow.From != arrow.To && kept.ContainsKey(arrow.From) && kept.ContainsKey(arrow.To))
            .ToList();

        var levels = Levels(kept.Keys, arrows);
        var boxes = new List<MapBox>();
        var position = new Dictionary<string, double>(StringComparer.Ordinal);
        var parents = arrows.ToLookup(arrow => arrow.To, arrow => arrow.From, StringComparer.Ordinal);
        var hasOther = map.Files.Any(file => file.Project is null) && (wanted is null || wanted.Contains(OtherId));
        var row = hasOther ? 1 : 0;
        foreach (var level in kept.Values.GroupBy(box => levels[box.Id]).OrderBy(group => group.Key))
        {
            // A box goes under the middle of what points at it, which keeps most arrows from crossing.
            var ordered = level
                .OrderBy(box => parents[box.Id].Where(position.ContainsKey).Select(id => position[id]).DefaultIfEmpty(0.5).Average())
                .ThenBy(box => box.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            for (var index = 0; index < ordered.Count; index++)
            {
                var box = ordered[index];
                var column = index % maxColumns;
                var inRow = Math.Min(maxColumns, ordered.Count - (index - column));
                position[box.Id] = (column + 0.5) / inRow;
                boxes.Add(new MapBox(box.Id, box.Title, box.IsPackage, box.Status, row + (index / maxColumns), column));
            }

            row += (ordered.Count + maxColumns - 1) / maxColumns;
        }

        if (hasOther)
        {
            boxes.Insert(0, new MapBox(OtherId, "Other changes", false, ChangeStatus.Changed, 0, 0));
        }

        return new ChangeMapGraph(boxes, arrows, candidates.Count - kept.Count);
    }

    // Each box's level is one below the lowest box that points at it. References that close a cycle are ignored.
    private static Dictionary<string, int> Levels(IEnumerable<string> ids, IReadOnlyList<MapArrow> arrows)
    {
        var targets = arrows.ToLookup(arrow => arrow.From, arrow => arrow.To, StringComparer.Ordinal);
        var all = ids.OrderBy(id => id, StringComparer.Ordinal).ToList();
        var state = new Dictionary<string, bool>(StringComparer.Ordinal); // false while visiting
        var order = new List<string>();
        var forward = new List<(string From, string To)>();

        void Visit(string id)
        {
            state[id] = false;
            foreach (var target in targets[id])
            {
                if (!state.TryGetValue(target, out var done))
                {
                    forward.Add((id, target));
                    Visit(target);
                }
                else if (done)
                {
                    forward.Add((id, target));
                }
            }

            state[id] = true;
            order.Add(id);
        }

        // Starting at boxes nothing points at keeps them on top.
        var pointedAt = new HashSet<string>(arrows.Select(arrow => arrow.To), StringComparer.Ordinal);
        foreach (var id in all.OrderBy(pointedAt.Contains))
        {
            if (!state.ContainsKey(id))
            {
                Visit(id);
            }
        }

        var levels = all.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        var outgoing = forward.ToLookup(edge => edge.From, edge => edge.To, StringComparer.Ordinal);
        for (var index = order.Count - 1; index >= 0; index--)
        {
            foreach (var target in outgoing[order[index]])
            {
                levels[target] = Math.Max(levels[target], levels[order[index]] + 1);
            }
        }

        return levels;
    }
}
