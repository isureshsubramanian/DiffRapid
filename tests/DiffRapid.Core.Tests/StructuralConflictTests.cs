using DiffRapid.Core.Merge;
using DiffRapid.Core.Text;
using DiffRapid.Semantic;

namespace DiffRapid.Core.Tests;

public class StructuralConflictTests
{
    private static readonly CSharpConflictResolver Resolver = new();

    private const string BaseMembers = "    public void A() { }\n";

    [Fact]
    public void Members_added_on_both_sides_are_both_kept()
    {
        var merged = Resolver.TryResolve(
            BaseMembers,
            BaseMembers + "\n    public void B() { }\n",
            BaseMembers + "\n    public void C() { }\n");
        Assert.Equal(BaseMembers + "\n    public void B() { }\n\n    public void C() { }\n", merged);
    }

    [Fact]
    public void A_member_changed_on_one_side_only_is_taken()
    {
        var merged = Resolver.TryResolve(
            "    public int A() => 1;\n    public int B() => 1;\n",
            "    public int A() => 2;\n    public int B() => 1;\n",
            "    public int A() => 1;\n    public int B() => 3;\n");
        Assert.Equal("    public int A() => 2;\n    public int B() => 3;\n", merged);
    }

    [Fact]
    public void Two_different_edits_of_one_member_are_left_alone()
    {
        Assert.Null(Resolver.TryResolve(
            "    public int A() => 1;\n", "    public int A() => 2;\n", "    public int A() => 3;\n"));
    }

    [Fact]
    public void The_same_addition_on_both_sides_appears_once()
    {
        var merged = Resolver.TryResolve("", "    int X;\n", "    int X;\n");
        Assert.Equal("    int X;\n", merged);
    }

    [Fact]
    public void Different_members_with_the_same_key_conflict()
    {
        Assert.Null(Resolver.TryResolve("", "    int X() => 1;\n", "    int X() => 2;\n"));
    }

    [Fact]
    public void A_deletion_wins_over_an_unchanged_member_but_not_over_an_edit()
    {
        var @base = "    public int A() => 1;\n    public int B() => 1;\n";
        Assert.Equal("    public int B() => 1;\n",
            Resolver.TryResolve(@base, "    public int B() => 1;\n", @base));
        Assert.Null(Resolver.TryResolve(@base, "    public int B() => 1;\n",
            "    public int A() => 9;\n    public int B() => 1;\n"));
    }

    [Fact]
    public void Using_directives_are_merged_as_a_set()
    {
        var merged = Resolver.TryResolve(
            "using System;\n",
            "using System;\nusing System.Linq;\n",
            "using System;\nusing System.Text;\n");
        Assert.Equal("using System;\nusing System.Linq;\nusing System.Text;\n", merged);
    }

    [Fact]
    public void Overloads_are_different_members()
    {
        var merged = Resolver.TryResolve(
            "    void F(int a) { }\n",
            "    void F(int a) { }\n    void F(string a) { }\n",
            "    void F(int a) { }\n    void F(long a) { }\n");
        Assert.NotNull(merged);
        Assert.Contains("F(string a)", merged);
        Assert.Contains("F(long a)", merged);
    }

    [Fact]
    public void Text_that_is_not_members_is_not_resolved()
    {
        Assert.Null(Resolver.TryResolve("x = 1;\n", "x = 2;\n", "x = 3;\n"));
        Assert.Null(Resolver.TryResolve("", "    void F( {\n", "    void G() { }\n"));
    }

    [Fact]
    public void Crlf_text_keeps_its_line_endings()
    {
        var merged = Resolver.TryResolve(
            "    int A;\r\n", "    int A;\r\n    int B;\r\n", "    int A;\r\n    int C;\r\n");
        Assert.Equal("    int A;\r\n    int B;\r\n    int C;\r\n", merged);
    }

    [Fact]
    public void A_diff3_conflict_file_is_resolved_through_the_text_api()
    {
        var text =
            "class K\n{\n<<<<<<< ours\n    int A() => 2;\n||||||| base\n    int A() => 1;\n=======\n    int A() => 3;\n>>>>>>> theirs\n}\n";
        // Two different edits of one member stay a conflict, with or without the structural resolver.
        Assert.Equal(1, ConflictResolver.ResolveConflictText(text).RemainingCount);
        Assert.Equal(1, ConflictResolver.ResolveConflictText(text, Resolver).RemainingCount);

        var additions =
            "class K\n{\n<<<<<<< ours\n    void A() { }\n    void B() { }\n||||||| base\n    void A() { }\n=======\n    void A() { }\n    void C() { }\n>>>>>>> theirs\n}\n";
        var resolved = ConflictResolver.ResolveConflictText(additions, Resolver);
        Assert.Equal(0, resolved.RemainingCount);
        Assert.Equal(SimpleResolutionKind.Structural, Assert.Single(resolved.Resolutions).Kind);
        Assert.Equal("class K\n{\n    void A() { }\n    void B() { }\n    void C() { }\n}\n", resolved.Text);
    }

    [Fact]
    public void A_session_conflict_is_resolved_and_marked_structural()
    {
        var @base = TextDocument.Parse("class K\n{\n    void A() { }\n}\n");
        var left = TextDocument.Parse("class K\n{\n    void A() { }\n    void B() { }\n}\n");
        var right = TextDocument.Parse("class K\n{\n    void A() { }\n    void C() { }\n}\n");
        var session = new MergeSession(ThreeWayMerger.Merge(@base, left, right));
        Assert.Equal(1, session.UnresolvedCount);
        var resolution = Assert.Single(ConflictResolver.ResolveSimple(session, Resolver));
        Assert.Equal(SimpleResolutionKind.Structural, resolution.Kind);
        Assert.Equal(0, session.UnresolvedCount);
        Assert.Contains("void B()", session.ToText());
        Assert.Contains("void C()", session.ToText());
    }
}

public class StructuralUsingAliasTests
{
    private static readonly CSharpConflictResolver Resolver = new();

    [Fact]
    public void Two_different_targets_for_one_alias_are_left_unresolved()
    {
        Assert.Null(Resolver.TryResolve(
            "using Id = System.Int32;\n",
            "using Id = System.Int64;\n",
            "using Id = System.Guid;\n"));
    }

    [Fact]
    public void An_alias_changed_on_one_side_only_is_taken_and_other_usings_still_merge()
    {
        var merged = Resolver.TryResolve(
            "using Id = System.Int32;\nusing System;\n",
            "using Id = System.Int64;\nusing System;\n",
            "using Id = System.Int32;\nusing System;\nusing System.Linq;\n");
        Assert.Equal("using Id = System.Int64;\nusing System;\nusing System.Linq;\n", merged);
    }
}
