using System.Diagnostics;

namespace DiffRapid.Core.Tests;

public sealed class RecipeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-recipe-" + Guid.NewGuid().ToString("N"));

    public RecipeTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "a"));
        Directory.CreateDirectory(Path.Combine(_root, "b"));
        File.WriteAllText(Path.Combine(_root, "a", "f.txt"), "one");
        File.WriteAllText(Path.Combine(_root, "b", "f.txt"), "two");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private (int Code, string Output) Cli(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(DiffRapid.Cli.Program).Assembly.Location);
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30000));
        Task.WaitAll(output, error);
        return (process.ExitCode, output.Result + error.Result);
    }

    private string Recipe(string json)
    {
        var path = Path.Combine(_root, "recipe.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void Steps_run_with_paths_relative_to_the_recipe_and_the_worst_exit_wins()
    {
        var recipe = Recipe("""
            { "variables": { "left": "a" },
              "steps": [
                { "name": "same", "run": ["diff", "${left}/f.txt", "${left}/f.txt"] },
                { "name": "different", "run": ["diff", "a/f.txt", "b/f.txt"] } ] }
            """);
        var result = Cli("run", recipe);
        Assert.Equal(1, result.Code);
        Assert.Contains("== same ==", result.Output);
        Assert.Contains("== different ==", result.Output);
        Assert.Contains("-one", result.Output);
    }

    [Fact]
    public void A_step_with_an_unexpected_exit_code_stops_the_recipe()
    {
        var recipe = Recipe("""
            { "steps": [
                { "name": "strict", "run": ["diff", "a/f.txt", "b/f.txt"], "expect": [0] },
                { "name": "never", "run": ["diff", "a/f.txt", "a/f.txt"] } ] }
            """);
        var result = Cli("run", recipe);
        Assert.Equal(2, result.Code);
        Assert.Contains("does not expect", result.Output);
        Assert.DoesNotContain("== never ==", result.Output);
    }

    [Fact]
    public void Continue_on_error_runs_the_remaining_steps()
    {
        var recipe = Recipe("""
            { "steps": [
                { "name": "strict", "run": ["diff", "a/f.txt", "b/f.txt"], "expect": [0], "continueOnError": true },
                { "name": "after", "run": ["diff", "a/f.txt", "a/f.txt"] } ] }
            """);
        var result = Cli("run", recipe);
        Assert.Equal(1, result.Code);
        Assert.Contains("== after ==", result.Output);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("RUN")]
    [InlineData("Mcp")]
    public void A_recipe_cannot_run_a_recipe_or_the_server_whatever_the_case(string command)
    {
        var recipe = Recipe("{ \"steps\": [ { \"run\": [\"" + command + "\", \"x.json\"] } ] }");
        var result = Cli("run", recipe);
        Assert.Equal(2, result.Code);
        Assert.Contains("cannot run", result.Output);
    }

    [Fact]
    public void Dry_run_prints_the_expanded_commands_and_runs_nothing()
    {
        var recipe = Recipe("""{ "variables": { "x": "a b" }, "steps": [ { "name": "n", "run": ["diff", "${x}", "${env:PATH}"] } ] }""");
        var result = Cli("run", recipe, "--dry-run", "--set", "x=c d");
        Assert.Equal(0, result.Code);
        Assert.Contains("n: diffrapid diff \"c d\"", result.Output);
        Assert.DoesNotContain("== n ==", result.Output);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{ "steps": [] }""")]
    [InlineData("""{ "steps": [ { "run": [] } ] }""")]
    [InlineData("""{ "steps": [ { "run": ["diff", "${missing}"] } ] }""")]
    [InlineData("""{ "steps": [ { "run": ["run", "other.json"] } ] }""")]
    [InlineData("""{ "steps": [ { "run": ["diff", 5] } ] }""")]
    public void An_invalid_recipe_is_a_usage_error(string json)
    {
        var result = Cli("run", Recipe(json));
        Assert.Equal(2, result.Code);
    }

    [Fact]
    public void A_missing_recipe_is_a_usage_error()
    {
        Assert.Equal(2, Cli("run", Path.Combine(_root, "nope.json")).Code);
        Assert.Equal(2, Cli("run").Code);
    }
}
