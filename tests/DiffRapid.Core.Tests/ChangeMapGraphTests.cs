using System.Linq;
using DiffRapid.Semantic.Changes;
using Xunit;

namespace DiffRapid.Core.Tests;

public class ChangeMapGraphTests
{
    private static ProjectNode Project(string name, ChangeStatus status = ChangeStatus.Unchanged) =>
        new(name, name, status, status == ChangeStatus.Unchanged ? 0 : 1, new SourceApiChange[0]);

    private static ProjectLink Link(string from, string to) => new(from, to, ChangeStatus.Unchanged);

    private static ChangeMapResult Map(ProjectNode[] projects, ProjectLink[] links, params PackageChange[] packages) =>
        new("a", null, projects, links, packages, 0, new ChangedFile[0], new string[0]);

    private static MapBox Box(ChangeMapGraph graph, string title) => graph.Boxes.Single(box => box.Title == title);

    [Fact]
    public void Dependencies_are_placed_below_what_uses_them()
    {
        var graph = ChangeMapGraph.Arrange(Map(
            new[] { Project("Core", ChangeStatus.Changed), Project("App"), Project("Data") },
            new[] { Link("App", "Data"), Link("App", "Core"), Link("Data", "Core") },
            new PackageChange("Core", "Serilog", ChangeStatus.Added, null, "4.0")));

        Assert.Equal(0, Box(graph, "App").Row);
        Assert.Equal(1, Box(graph, "Data").Row);
        Assert.Equal(2, Box(graph, "Core").Row);
        Assert.Equal(3, Box(graph, "Serilog").Row);
        Assert.True(Box(graph, "Serilog").IsPackage);
        Assert.Equal(4, graph.Arrows.Count);
        Assert.Equal(0, graph.Hidden);
    }

    [Fact]
    public void Files_outside_every_project_get_a_box_of_their_own_in_the_top_row()
    {
        var map = Map(new[] { Project("App", ChangeStatus.Changed), Project("Core") }, new[] { Link("App", "Core") }) with
        {
            ChangedFiles = 2,
            Files = new[] { new ChangedFile("README.md", ChangeStatus.Changed, null), new ChangedFile("App", ChangeStatus.Changed, "App") },
        };

        var other = ChangeMapGraph.Arrange(map, onlyNearChanges: true).Boxes.Single(box => box.Id == ChangeMapGraph.OtherId);

        Assert.Equal("Other changes", other.Title);
        Assert.Equal(0, other.Row);
        Assert.Equal(1, ChangeMapGraph.Arrange(map).Boxes.Single(box => box.Title == "App").Row);
        Assert.DoesNotContain(ChangeMapGraph.Arrange(Map(new[] { Project("App") }, new ProjectLink[0])).Boxes, box => box.Id == ChangeMapGraph.OtherId);
    }

    [Fact]
    public void Only_the_wanted_boxes_are_placed()
    {
        var map = Map(
            new[] { Project("App", ChangeStatus.Changed), Project("Core", ChangeStatus.Changed), Project("Data") },
            new[] { Link("App", "Core"), Link("App", "Data") },
            new PackageChange("Core", "Serilog", ChangeStatus.Added, null, "4.0")) with
        {
            Files = new[] { new ChangedFile("README.md", ChangeStatus.Changed, null) },
        };

        Assert.Equal(
            new[] { "App", "Core" },
            ChangeMapGraph.Arrange(map, onlyIds: new[] { "App", "Core" }).Boxes.Select(box => box.Title).ToArray());
        Assert.Equal(
            new[] { "Other changes" },
            ChangeMapGraph.Arrange(map, onlyIds: new[] { ChangeMapGraph.OtherId }).Boxes.Select(box => box.Title).ToArray());
        Assert.Equal(
            new[] { "Core", "Serilog" },
            ChangeMapGraph.Arrange(map, onlyIds: new[] { "Core", ChangeMapGraph.PackageId("serilog") }).Boxes.Select(box => box.Title).ToArray());
        Assert.Equal(
            new[] { "Other changes", "App", "Core", "Data", "Serilog" }.OrderBy(title => title),
            ChangeMapGraph.Arrange(map).Boxes.Select(box => box.Title).OrderBy(title => title));
    }

    [Fact]
    public void A_reference_cycle_is_still_placed()
    {
        var graph = ChangeMapGraph.Arrange(Map(
            new[] { Project("A"), Project("B"), Project("C") },
            new[] { Link("A", "B"), Link("B", "C"), Link("C", "A") }));

        Assert.Equal(new[] { 0, 1, 2 }, graph.Boxes.Select(box => box.Row).ToArray());
    }

    [Fact]
    public void Projects_away_from_changes_can_be_left_out()
    {
        var map = Map(
            new[] { Project("App"), Project("Core", ChangeStatus.Changed), Project("Other") },
            new[] { Link("App", "Core") });

        var graph = ChangeMapGraph.Arrange(map, onlyNearChanges: true);

        Assert.Equal(new[] { "App", "Core" }, graph.Boxes.Select(box => box.Title).ToArray());
        Assert.Equal(1, graph.Hidden);
    }

    [Fact]
    public void Changes_are_kept_when_there_is_not_room()
    {
        var projects = Enumerable.Range(0, 20).Select(i => Project("P" + i.ToString("00")))
            .Append(Project("Zed", ChangeStatus.Added))
            .ToArray();

        var graph = ChangeMapGraph.Arrange(Map(projects, new ProjectLink[0]), maxBoxes: 8, maxColumns: 3);

        Assert.Contains(graph.Boxes, box => box.Title == "Zed");
        Assert.Equal(8, graph.Boxes.Count);
        Assert.Equal(13, graph.Hidden);
        Assert.Equal(3, graph.Boxes.Select(box => box.Row).Distinct().Count());
        Assert.All(graph.Boxes, box => Assert.InRange(box.Column, 0, 2));
    }
}
