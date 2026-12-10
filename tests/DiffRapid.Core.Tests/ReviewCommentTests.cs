using System.Text;
using DiffRapid.Core.Comparison;
using DiffRapid.Core.Output;
using DiffRapid.Core.Text;

namespace DiffRapid.Core.Tests;

public class ReviewCommentTests
{
    private static readonly TextDiffResult Result = TextComparer.Compare(TextDocument.Parse("a\nb\n"), TextDocument.Parse("a\nc\n"), CompareOptions.Default);
    private static readonly FileReportOptions Options = new()
    {
        Comments = new[] { new ReviewComment(ReviewSide.Right, 2, "Why <c>?"), new ReviewComment(ReviewSide.Left, 2, "was b") },
    };

    [Fact]
    public void Markdown_lists_the_comments()
    {
        var writer = new StringWriter();
        FileReportWriter.WriteMarkdown(Result, Options, writer);
        var text = writer.ToString();
        Assert.Contains("### Review comments", text);
        Assert.Contains("**Right line 2:**", text);
        Assert.Contains("**Left line 2:** was b", text);
    }

    [Fact]
    public void Html_encodes_the_comments()
    {
        var writer = new StringWriter();
        FileReportWriter.WriteHtml(Result, Options, writer);
        var text = writer.ToString();
        Assert.Contains("Review comments", text);
        Assert.Contains("Why &lt;c&gt;?", text);
        Assert.DoesNotContain("Why <c>?", text);
    }

    [Fact]
    public void Json_has_a_comments_array_only_when_there_are_comments()
    {
        var with = new MemoryStream();
        JsonReportWriter.WriteFile(Result, Options, with);
        Assert.Contains("\"comments\"", Encoding.UTF8.GetString(with.ToArray()));
        var without = new MemoryStream();
        JsonReportWriter.WriteFile(Result, new FileReportOptions(), without);
        Assert.DoesNotContain("\"comments\"", Encoding.UTF8.GetString(without.ToArray()));
    }

    [Theory]
    [InlineData("l:3:note", true)]
    [InlineData("right:10:a: b", true)]
    [InlineData("x:3:note", false)]
    [InlineData("l:0:note", false)]
    [InlineData("l:3:", false)]
    [InlineData("l:3", false)]
    public void Comments_parse_from_text(string value, bool ok)
    {
        Assert.Equal(ok, ReviewComment.TryParse(value, out _));
    }
}
