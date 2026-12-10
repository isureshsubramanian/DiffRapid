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
        var steps = ParseRecipe(File.ReadAllText(path), recipeDirectory, args.Values("set"), args.Has("trust"), args.Has("dry-run"));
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
    internal static IReadOnlyList<RecipeStep> ParseRecipe(string json, string recipeDirectory, IReadOnlyList<string> overrides, bool trusted = false, bool maskEnvironment = false)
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
            var budget = new ExpansionBudget();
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
                        ? Expand(argument.GetString()!, variables, maskEnvironment, budget)
                        : throw new UsageException($"Step {number}: every item of \"run\" must be a string."));
                }

                if (string.Equals(arguments[0], "run", StringComparison.OrdinalIgnoreCase) || string.Equals(arguments[0], "mcp", StringComparison.OrdinalIgnoreCase))
                {
                    throw new UsageException($"Step {number}: a recipe cannot run '{arguments[0]}'.");
                }

                if (!trusted)
                {
                    CheckRecipePolicy(number, arguments);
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

    private const int MaxExpandedArgumentChars = 64 * 1024;
    private const int MaxExpandedRecipeChars = 4 * 1024 * 1024;

    // Counts the characters every expansion produces, so a recipe cannot repeat a large variable until memory runs out.
    private sealed class ExpansionBudget
    {
        private long _total;

        public void Add(int length)
        {
            _total += length;
            if (_total > MaxExpandedRecipeChars)
            {
                throw new UsageException($"The recipe expands to more than {MaxExpandedRecipeChars} characters.");
            }
        }
    }

    private static string Expand(string text, IReadOnlyDictionary<string, string> variables, bool maskEnvironment, ExpansionBudget budget)
    {
        var produced = 0;
        void Count(int length)
        {
            produced += length;
            budget.Add(length);
            if (produced > MaxExpandedArgumentChars)
            {
                throw new UsageException($"A recipe argument expands to more than {MaxExpandedArgumentChars} characters.");
            }
        }

        try
        {
            return VariablePattern.Replace(text, match =>
            {
                var name = match.Groups[1].Value;
                string value;
                if (name.StartsWith("env:", StringComparison.Ordinal))
                {
                    // A preview (--dry-run) is often pasted into logs and chats, so it never shows a secret.
                    value = maskEnvironment
                        ? "${" + name + "}"
                        : Environment.GetEnvironmentVariable(name.Substring(4))
                            ?? throw new UsageException($"The environment variable '{name.Substring(4)}' is not set.");
                }
                else
                {
                    value = variables.TryGetValue(name, out var found)
                        ? found
                        : throw new UsageException($"The recipe uses ${{{name}}}, which is not defined; add it to \"variables\" or pass --set {name}=value.");
                }

                Count(value.Length);
                return value;
            });
        }
        catch (RegexMatchTimeoutException)
        {
            throw new UsageException("A recipe argument took too long to expand.");
        }
    }

    private static readonly string[] RecipeBlockedCommands = { "run", "mcp", "explain", "sync", "apply", "git-config" };
    private static readonly string[] RecipeBlockedOptions = { "--api-key-env", "--api-key", "--endpoint", "--azure-deployment", "--api-version" };

    // A recipe may be someone else's file, so by default it can only compare: it cannot run other programs (an Exec
    // plugin), send content to a service or read a secret for one, change files, or start another recipe or the server.
    // --trust lifts the rules for a recipe the caller has read.
    private static void CheckRecipePolicy(int number, IReadOnlyList<string> arguments)
    {
        var command = arguments[0].ToLowerInvariant();
        if (Array.IndexOf(RecipeBlockedCommands, command) >= 0)
        {
            throw new UsageException($"Step {number}: a recipe cannot run '{arguments[0]}' unless it is run with --trust.");
        }

        for (var i = 1; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var name = argument.IndexOf('=') is var eq and > 0 ? argument.Substring(0, eq) : argument;
            if (Array.Exists(RecipeBlockedOptions, o => string.Equals(o, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new UsageException($"Step {number}: a recipe cannot use '{name}' unless it is run with --trust.");
            }

            if (string.Equals(name, "--prediffer", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "--unpacker", StringComparison.OrdinalIgnoreCase))
            {
                var pipeline = name.Length < argument.Length ? argument.Substring(name.Length + 1) : i + 1 < arguments.Count ? arguments[i + 1] : string.Empty;
                foreach (var stage in pipeline.Split('|'))
                {
                    var first = stage.Trim().Split(new[] { ' ', '\t' }, 2)[0];
                    if (string.Equals(first, "Exec", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new UsageException($"Step {number}: a recipe cannot run a program (Exec) unless it is run with --trust.");
                    }
                }
            }
        }
    }


    private static string QuoteArgument(string argument) =>
        argument.Length == 0 || argument.Any(char.IsWhiteSpace) ? "\"" + argument.Replace("\"", "\\\"") + "\"" : argument;
}
