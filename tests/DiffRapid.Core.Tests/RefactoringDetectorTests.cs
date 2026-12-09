using DiffRapid.Core.Comparison;
using DiffRapid.Core.Text;

namespace DiffRapid.Core.Tests;

public class RefactoringDetectorTests
{
    private static TextDiffResult Compare(string left, string right) =>
        TextComparer.Compare(TextDocument.Parse(left), TextDocument.Parse(right));

    [Fact]
    public void A_rename_on_several_lines_is_one_group()
    {
        var result = Compare(
            "int count = 0;\nfoo();\ncount++;\nbar();\nreturn count;\n",
            "int total = 0;\nfoo();\ntotal++;\nbar();\nreturn total;\n");
        var report = result.Refactorings;
        var group = Assert.Single(report.Groups);
        Assert.Equal(RefactoringKind.Rename, group.Kind);
        Assert.Equal("count", group.OldName);
        Assert.Equal("total", group.NewName);
        Assert.Equal(3, group.LineCount);
        Assert.Equal(3, group.Hunks.Count);
        Assert.Equal("Renamed 'count' to 'total' (3 lines)", group.Summary);
        Assert.Equal(new[] { 0, 1, 2 }, report.MechanicalHunks);
    }

    [Fact]
    public void A_single_line_rename_is_not_reported()
    {
        var result = Compare("int count = 0;\nfoo();\n", "int total = 0;\nfoo();\n");
        Assert.Empty(result.Refactorings.Groups);
        Assert.Empty(result.Refactorings.MechanicalHunks);
    }

    [Fact]
    public void A_line_with_another_edit_is_not_a_rename()
    {
        var result = Compare(
            "a = count + 1;\nfoo();\nb = count;\n",
            "a = total + 2;\nfoo();\nb = total;\n");
        // The first line also changed 1 to 2, so only the second line explains the substitution: below the minimum.
        Assert.Empty(result.Refactorings.Groups);
    }

    [Fact]
    public void An_unrelated_change_beside_a_rename_is_not_mechanical()
    {
        var result = Compare(
            "x(count);\nkeep();\ny(count);\nkeep2();\nz = 1;\n",
            "x(total);\nkeep();\ny(total);\nkeep2();\nz = 2;\n");
        var report = result.Refactorings;
        Assert.Equal(2, Assert.Single(report.Groups).LineCount);
        Assert.Equal(new[] { 0, 1 }, report.MechanicalHunks);
        Assert.Equal(3, result.DifferenceCount);
    }

    [Fact]
    public void Two_different_renames_make_two_groups()
    {
        var result = Compare(
            "a(x);\nm();\na(x);\nn();\nb(y);\no();\nb(y);\n",
            "a(p);\nm();\na(p);\nn();\nb(q);\no();\nb(q);\n");
        Assert.Equal(new[] { "x", "y" }, result.Refactorings.Groups.Select(g => g.OldName).OrderBy(n => n));
    }

    [Fact]
    public void One_old_name_mapped_to_two_new_names_on_a_line_is_not_a_rename()
    {
        var result = Compare("f(a, a);\nm();\nf(a, a);\n", "f(b, c);\nm();\nf(b, c);\n");
        Assert.Empty(result.Refactorings.Groups);
    }

    [Fact]
    public void A_moved_block_is_a_move_group()
    {
        var result = Compare(
            "one\ntwo\nthree\nfour\nfive\nsix\nA\nB\nC\nD\n",
            "A\nB\nC\nD\none\ntwo\nthree\nfour\nfive\nsix\n");
        var move = Assert.Single(result.Refactorings.Groups, g => g.Kind == RefactoringKind.Move);
        Assert.True(move.LineCount >= 4);
        Assert.NotNull(move.LeftStart);
        Assert.StartsWith("Moved ", move.Summary);
    }

    [Fact]
    public void Identical_files_have_no_refactorings()
    {
        Assert.Same(RefactoringReport.Empty, Compare("a\n", "a\n").Refactorings);
    }

    [Fact]
    public void The_report_is_computed_once()
    {
        var result = Compare("a(x);\nm();\na(x);\n", "a(y);\nm();\na(y);\n");
        Assert.Same(result.Refactorings, result.Refactorings);
    }
}

public class RefactoringDetectorScaleTests
{
    [Fact]
    public void Thousands_of_distinct_renames_are_grouped_in_linear_time_and_can_be_cancelled()
    {
        var left = new System.Text.StringBuilder();
        var right = new System.Text.StringBuilder();
        for (var i = 0; i < 8000; i++)
        {
            left.Append("a").Append(i).Append(" = 1;\na").Append(i).Append(" = 2;\nkeep").Append(i).Append(";\n");
            right.Append("b").Append(i).Append(" = 1;\nb").Append(i).Append(" = 2;\nkeep").Append(i).Append(";\n");
        }

        var result = TextComparer.Compare(TextDocument.Parse(left.ToString()), TextDocument.Parse(right.ToString()));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = result.GetRefactorings(CancellationToken.None);
        watch.Stop();
        Assert.Equal(8000, report.Groups.Count);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"Detection took {watch.ElapsedMilliseconds} ms");

        var fresh = TextComparer.Compare(TextDocument.Parse(left.ToString()), TextDocument.Parse(right.ToString()));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => fresh.GetRefactorings(cancelled.Token));
    }

    [Fact]
    public void A_very_long_identifier_is_shortened_in_the_summary()
    {
        var name = new string('x', 500);
        var result = TextComparer.Compare(
            TextDocument.Parse(name + " = 1;\n" + name + " = 2;\n"),
            TextDocument.Parse("y = 1;\ny = 2;\n"));
        var group = Assert.Single(result.GetRefactorings(CancellationToken.None).Groups);
        Assert.True(group.Summary.Length < 250);
    }
}
