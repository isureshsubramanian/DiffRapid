using DiffRapid.Core.Comparison;
using DiffRapid.Core.Output;

namespace DiffRapid.Core.Tests;

public sealed class ComparisonSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-session-" + Guid.NewGuid().ToString("N"));

    public ComparisonSessionTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void A_session_round_trips_with_comments_and_anchors()
    {
        // Outside the session file's folder, so the paths are saved as they are; absolute on every platform.
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere");
        var session = new ComparisonSession(
            false, Path.Combine(outside, "left.txt"), Path.Combine(outside, "right.txt"),
            new[] { new ReviewComment(ReviewSide.Right, 4, "why?") },
            new[] { new LineAnchor(0, 2), new LineAnchor(5, 9) });
        var file = Path.Combine(_root, "s.diffrapid");
        session.Save(file);
        var loaded = ComparisonSession.Load(file);
        Assert.False(loaded.IsFolder);
        Assert.Equal(session.Left, loaded.Left);
        Assert.Equal(session.Comments, loaded.Comments);
        Assert.Equal(session.Anchors, loaded.Anchors);
    }

    [Fact]
    public void Relative_paths_are_resolved_against_the_session_file()
    {
        var file = Path.Combine(_root, "s.diffrapid");
        File.WriteAllText(file, """{ "version": 1, "kind": "folder", "left": "a", "right": "../b" }""");
        var loaded = ComparisonSession.Load(file);
        Assert.True(loaded.IsFolder);
        Assert.Equal(Path.Combine(_root, "a"), loaded.Left);
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "..", "b")), loaded.Right);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{ "version": 2, "kind": "file", "left": "a", "right": "b" }""")]
    [InlineData("""{ "version": 1, "kind": "tree", "left": "a", "right": "b" }""")]
    [InlineData("""{ "version": 1, "kind": "file", "left": "", "right": "b" }""")]
    [InlineData("""{ "version": 1, "kind": "file", "left": "a", "right": "b", "comments": [ { "side": "up", "line": 1, "text": "x" } ] }""")]
    [InlineData("""{ "version": 1, "kind": "file", "left": "a", "right": "b", "comments": [ { "side": "left", "line": 0, "text": "x" } ] }""")]
    [InlineData("""{ "version": 1, "kind": "file", "left": "a", "right": "b", "anchors": [ { "left": 5, "right": 5 }, { "left": 3, "right": 7 } ] }""")]
    public void An_invalid_session_is_refused(string text)
    {
        var file = Path.Combine(_root, "bad.diffrapid");
        File.WriteAllText(file, text);
        Assert.Throws<InvalidDataException>(() => ComparisonSession.Load(file));
    }

    [Fact]
    public void A_session_needs_two_paths()
    {
        Assert.Throws<ArgumentException>(() => new ComparisonSession(false, "", "b"));
    }
}

public class ComparisonSessionSafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-session-" + Guid.NewGuid().ToString("N"));

    public ComparisonSessionSafetyTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("\\\\host\\share\\a.txt")]
    [InlineData("//host/share/a.txt")]
    [InlineData("\\\\?\\C:\\a.txt")]
    public void Network_and_device_paths_are_refused(string path)
    {
        var json = "{ \"version\": 1, \"kind\": \"file\", \"left\": \"" + path + "\", \"right\": \"b\" }";
        Assert.Throws<InvalidDataException>(() => ComparisonSession.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)), _root));
    }

    [Fact]
    public void A_side_inside_the_session_folder_is_saved_relative()
    {
        var file = Path.Combine(_root, "s.diffrapid");
        var session = new ComparisonSession(false, Path.Combine(_root, "l.txt"), Path.Combine(_root, "sub", "r.txt"));
        session.Save(file);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain(_root.Replace("\\", "\\\\"), text);
        Assert.Equal(Path.Combine(_root, "sub", "r.txt"), ComparisonSession.Load(file).Right);
    }
}
