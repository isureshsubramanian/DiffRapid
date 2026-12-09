using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DiffRapid.Cli;

/// <summary>
/// A recipe is a JSON file that runs a list of diffrapid commands, so a comparison can be saved, shared and repeated:
/// <code>
/// { "variables": { "old": "build-1", "new": "build-2" },
///   "steps": [
///     { "name": "folders", "run": ["dir", "${old}", "${new}", "--method", "hash"] },
///     { "name": "config",  "run": ["struct", "${old}/app.json", "${new}/app.json"], "expect": [0, 1] } ] }
/// </code>
/// Relative paths are relative to the recipe's folder. <c>${name}</c> is a variable (from the file or
/// <c>--set name=value</c>), <c>${env:NAME}</c> an environment variable and <c>${recipeDir}</c> the recipe's folder.
/// </summary>
internal static partial class Program
{
    private const int MaxRecipeBytes = 1024 * 1024;
    private const int MaxRecipeSteps = 1000;
    private static readonly Regex VariablePattern = new(@"\$\{([^}]+)\}", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static async Task<int> RunRecipeAsync(ParsedArgs args, CancellationToken cancellationToken)
    {
        if (args.Positionals.Count != 1)
        {
            throw new UsageException("run needs exactly one recipe file.");
        }

        var path = Path.GetFullPath(args.Positionals[0]);
        if (!File.Exists(path))
        {
            throw new UsageException($"The recipe '{path}' does not exist.");
        }

        if (new FileInfo(path).Length > MaxRecipeBytes)
        {
            throw new UsageException($"The recipe is longer than {MaxRecipeBytes} bytes.");
        }

        var recipeDirectory = Path.GetDirectoryName(path)!;
        var steps = ParseRecipe(File.ReadAllText(path), recipeDirectory, args.Values("set"));
        if (args.Has("dry-run"))
        {
            foreach (var step in steps)
            {
                Console.Out.WriteLine(TerminalText.Escape($"{step.Name}: diffrapid {string.Join(" ", step.Run.Select(QuoteArgument))}"));
            }

            return ExitSame;
        }

        var previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(recipeDirectory);
        try
        {
            var worst = ExitSame;
            foreach (var step in steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Console.Error.WriteLine(TerminalText.Escape($"== {step.Name} =="));
                var code = await RunAsync(step.Run.ToArray(), cancellationToken).ConfigureAwait(false);
                worst = Math.Max(worst, code);
                if (!step.Expect.Contains(code))
                {
                    Console.Error.WriteLine(TerminalText.Escape($"Step '{step.Name}' ended with exit code {code}, which the recipe does not expect."));
                    if (!step.ContinueOnError)
                    {
                        return Math.Max(worst, ExitError);
                    }
                }
            }

            return worst;
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }
    }

    internal sealed record RecipeStep(string Name, IReadOnlyList<string> Run, IReadOnlyList<int> Expect, bool ContinueOnError);

    /// <exception cref="UsageException">The recipe is not valid.</exception>
    internal static IReadOnlyList<RecipeStep> ParseRecipe(string json, string recipeDirectory, IReadOnlyList<string> overrides)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 });
        }
        catch (JsonException ex)
        {
            throw new UsageException("The recipe is not valid JSON: " + ex.Message);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("steps", out var stepList) || stepList.ValueKind != JsonValueKind.Array)
            {
                throw new UsageException("The recipe needs a \"steps\" array.");
            }

            var variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["recipeDir"] = recipeDirectory };
            if (root.TryGetProperty("variables", out var declared) && declared.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in declared.EnumerateObject())
                {
                    variables[property.Name] = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString()!
                        : throw new UsageException($"Variable '{property.Name}' must be a string.");
                }
            }

            foreach (var item in overrides)
            {
                var equals = item.IndexOf('=');
                if (equals <= 0)
                {
                    throw new UsageException($"--set needs name=value, not '{item}'.");
                }

                variables[item.Substring(0, equals)] = item.Substring(equals + 1);
            }

            if (stepList.GetArrayLength() == 0 || stepList.GetArrayLength() > MaxRecipeSteps)
            {
                throw new UsageException($"A recipe needs between 1 and {MaxRecipeSteps} steps.");
            }

            var steps = new List<RecipeStep>();
            var number = 0;
            foreach (var step in stepList.EnumerateArray())
            {
                number++;
                if (step.ValueKind != JsonValueKind.Object || !step.TryGetProperty("run", out var run) || run.ValueKind != JsonValueKind.Array || run.GetArrayLength() == 0)
                {
                    throw new UsageException($"Step {number} needs a \"run\" array: the command and its arguments.");
                }

                var arguments = new List<string>();
                foreach (var argument in run.EnumerateArray())
                {
                    arguments.Add(argument.ValueKind == JsonValueKind.String
                        ? Expand(argument.GetString()!, variables)
                        : throw new UsageException($"Step {number}: every item of \"run\" must be a string."));
                }

                if (string.Equals(arguments[0], "run", StringComparison.OrdinalIgnoreCase) || string.Equals(arguments[0], "mcp", StringComparison.OrdinalIgnoreCase))
                {
                    throw new UsageException($"Step {number}: a recipe cannot run '{arguments[0]}'.");
                }

                var expect = new List<int> { ExitSame, ExitDifferent };
                if (step.TryGetProperty("expect", out var expected) && expected.ValueKind == JsonValueKind.Array)
                {
                    expect = expected.EnumerateArray().Select(e => e.GetInt32()).ToList();
                }

                var name = step.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : $"step {number}";
                var proceed = step.TryGetProperty("continueOnError", out var c) && c.ValueKind == JsonValueKind.True;
                steps.Add(new RecipeStep(name, arguments, expect, proceed));
            }

            return steps;
        }
    }

    private static string Expand(string text, IReadOnlyDictionary<string, string> variables)
    {
        try
        {
            return VariablePattern.Replace(text, match =>
            {
                var name = match.Groups[1].Value;
                if (name.StartsWith("env:", StringComparison.Ordinal))
                {
                    return Environment.GetEnvironmentVariable(name.Substring(4))
                        ?? throw new UsageException($"The environment variable '{name.Substring(4)}' is not set.");
                }

                return variables.TryGetValue(name, out var value)
                    ? value
                    : throw new UsageException($"The recipe uses ${{{name}}}, which is not defined; add it to \"variables\" or pass --set {name}=value.");
            });
        }
        catch (RegexMatchTimeoutException)
        {
            throw new UsageException("A recipe argument took too long to expand.");
        }
    }

    private static string QuoteArgument(string argument) =>
        argument.Length == 0 || argument.Any(char.IsWhiteSpace) ? "\"" + argument.Replace("\"", "\\\"") + "\"" : argument;
}
