using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiffRapid.Hosting;

namespace DiffRapid.Cli;

/// <summary>
/// Headless entry point. Exit codes follow the common diff-tool convention:
/// 0 = identical (or merged cleanly), 1 = different (or conflicts remain), 2 = error.
/// </summary>
internal static partial class Program
{
    private const int ExitSame = 0;
    private const int ExitDifferent = 1;
    private const int ExitError = 2;

    private const string Usage =
        """
        DiffRapid command line

        Usage:
          diffrapid info <file>
          diffrapid patch <left> <right> [-o <file>] [-u <n>] [compare options]
                         Exit code 1 when the patch is not empty, 0 when the inputs match.
          diffrapid explain <left> <right> --endpoint <URL> --model <name>
          diffrapid explain --conflicts <file-with-markers> --endpoint <URL> --model <name>
                         [--api-key-env <VAR>] [--azure-deployment <name> --api-version <version>] [--no-redact]
                         Sends redacted text to the configured endpoint; prints explanations or proposals without writing files.
          diffrapid patch-view <patchfile> [--export <folder>]
                         Lists the files a patch changes (+added -removed) without a target; --export writes each file's
                         before/after text so the two can be compared.
          diffrapid apply <patchfile> [--dir <root>] [--reverse] [--fuzz <0..2>]
                          [--dry-run] [--ignore-whitespace]
          diffrapid dir <left> <right> [--method full|quick|binary|date|date-size|size|existence|hash]
                         [--left-rev <rev>] [--right-rev <rev>]  read that side from Git at a revision
                         Either side may be a .zip, .nupkg, .vsix, .jar or .war file; it is unpacked to a temporary folder.
                         With one folder and one --left-rev or --right-rev, the revision is compared with the folder now.
                         [--no-recurse] [--include <glob>] [--exclude <glob>] [--json]
                         [--only different|left|right|all]
                         [--filter-file <path>]  apply .flt file and folder rules
                         [--report <file>] [--report-format html|csv] [--include-identical]
                         Report format defaults to the extension (.html/.htm/.csv).
                         [--include-diffs]  embed each changed file's side-by-side diff in an HTML report
                         --json prints a versioned schema ("version": 1) with camelCase names.
                         [--renames] [--similarity <0..1>]  pair renamed and moved files
          diffrapid dir3 <base> <left> <right> [--method ...] [--no-recurse] [--include <glob>]
                         [--exclude <glob>] [--filter-file <path>] [--json]
                         Exit code 1 when an entry conflicts or cannot be read.
          diffrapid diff  <left> <right> [options]
                         .docx, .xlsx and .pptx files are compared as their text.
          diffrapid diff  <left> <right> --report html|md|json [-o <file>]   report instead of the unified diff
          diffrapid diff <file> --rev <revision> [options]
                         --comment <l|r>:<line>:<text>  add a review note to --report output (repeatable)
                         --align <l>:<r>  match line l of the left file with line r of the right file (repeatable)
                         --refactorings  also list renames and moves on stderr (the JSON report always includes them)
          diffrapid log <file> [-n <count>]
                         Git: HEAD, HEAD~1, :0; TFVC: C123, T, W.
          diffrapid history list <file> [--store <dir>]
          diffrapid history show <file> <n> [--store <dir>]
          diffrapid history diff <file> <n> [<m>] [--store <dir>] [compare options]
          diffrapid history snapshot <file> [--label <text>] [--store <dir>]
          diffrapid history prune [--store <dir>]
                         Snapshot 1 is newest; diff without <m> compares against the current file.
                         Default store: %LOCALAPPDATA%\DiffRapid\History. Default label: Saved.
          diffrapid merge <base> <left> <right> [-o <output>] [--diff3] [--algorithm <name>]
          diffrapid split-conflicts <file> [--out-dir <dir>]
                         Writes the left, right and (diff3) base versions of a file with conflict markers.
                         Exit code 1 when conflicts were split, 0 when there are none.
          diffrapid sync <left> <right> --profile mirror-right|mirror-left|update|update-both
                         [--dry-run] [--yes] [--include <glob>] [--exclude <glob>] [--filter-file <path>]
                         Prints the plan; --yes carries it out.
          diffrapid table <left> <right> [--delimiter <c|tab|auto>] [--quote <c>] [--no-header]
                         [--key <col,...>] [--ignore-column <col>] [--by-position] [--ignore-case] [--trim]
                         [--tolerance <n>] [--relative-tolerance <n>] [--ignore-order] (with --key)
                         [--report md|html [-o <file>]] [--quiet]
                         Compares CSV/TSV/delimited files by row and cell; columns are header names or numbers from 1.
          diffrapid hex <left> <right> [--resync] [--bytes-per-line 8|16|32] [--context <n>] [--summary]
                         Binary compare shown as hex; --resync finds insertions and deletions (up to 64 MB).
          diffrapid run <recipe.json> [--set name=value] [--dry-run] [--trust]
                         Runs the commands listed in a JSON recipe (steps of {"run": [...], "expect": [0,1]}); ${name},
                         ${env:NAME} and ${recipeDir} expand; relative paths are relative to the recipe. Exit: the worst step.
          diffrapid snapshot create <folder> -o <file> [--include <glob>] [--exclude <glob>] [--filter-file <path>] [--no-recurse]
          diffrapid snapshot compare <snapshot> <folder> [--quick] [--json] [--include ...] [--exclude ...]
                         Saves a manifest (path, size, time, xxHash64) of a folder and later compares the folder with it;
                         --quick trusts equal size and time instead of reading the file. Exit 1 when the folder changed.
          diffrapid resolve <file> [-o <file>] [--structural]
                         Resolves identical, whitespace-only and different-line conflicts; exit 1 if any remain.
                         --structural (C# files with diff3 markers) also merges members and usings added or edited by both sides.
          diffrapid struct <left> <right> [--format auto|xml|json|yaml|msbuild|resx] [--array-key <name>]
                         [--ordered]  compare by keys; --ordered also reports moved entries
                         List items are matched by id, name or key when each has a unique one; --array-key names another.
          diffrapid semantic <left.cs> <right.cs> [--ignore usings,format,comments,regions]
                         Compares C# files member by member and prints the member tree.
          diffrapid git-config [--global]        print setup commands for Git Bash / POSIX shells
          diffrapid image <left> <right> [--tolerance <0..255>] [--diff-out <file.png>]
                         [--ignore-alpha] [--max-offset <n>]
                         Compares PNG or BMP images; --diff-out writes the differences highlighted.
          diffrapid api <left.dll|.nupkg> [<right.dll|.nupkg>] [--breaking-only]
                         One file: print its public API. Two: list API changes, marking breaking ones.
          diffrapid map <from> [<to>] [--dir <repo>] [--json]
                         What changed between two Git revisions, by project: references, packages and the public API of
                         C# source. Without <to>, compares with the working tree. Exit 1 when anything changed.
          diffrapid plugins                      list the built-in unpackers and prediffers
          diffrapid mcp [--root <dir>]...         print MCP client registration JSON; each --root is a folder the server may read

        Compare options:
          --algorithm <default|minimal|patience|histogram|none>   (default: histogram)
          --ignore-whitespace <change|all>      also: /ignorews:1 (change) /ignorews:2 (all)
          --ignore-case                         also: /ignorecase
          --ignore-blank-lines                  also: /ignoreblanklines
          --ignore-eol                          also: /ignoreeol
          --ignore-numbers
          --ignore-missing-trailing-eol

        diff options:
          --cp <codepage>                       force encoding for both files
          --line-filter <regex>                 ignore matching changed hunks (repeatable)
          --substitute <find>=<replace>          regex replacement for comparison (repeatable)
          -u, --context <n>                     lines of context in the unified diff (default: 3)
          --left-label <text>, --right-label <text>
          --quiet                               only set the exit code
          --unpacker <pipeline>                 turn files into text first: auto, ZipEntries, "PrettifyJson | SortLines"
          --prediffer <pipeline>                transform text before comparing, e.g. "IgnoreComments c | ToLower"

        merge options:
          -o, --output <file>                   write the merged result to a file (default: stdout)
          --diff3                               include base text in conflict markers
          --algorithm <name>                    as for compare; lines are compared exactly, so other
                                                compare options are refused
          /dl <text>, /dm <text>, /dr <text>     local, base, and remote conflict labels

        Options:
          Each command accepts only the options listed for it; others are an error (exit code 2).
          --                                    end of options; later arguments are file names
          --name=value or --name value          a separate value may not start with --
          /name                                 Windows only; elsewhere an argument starting with / is a path

        Exit codes: 0 identical/clean, 1 different/conflicts, 2 error.
        """;

    /// <summary>Runs the requested command and returns its exit code; the first Ctrl+C cancels the command.</summary>
    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new ConsoleCancellation();
        return await RunAsync(args, cancellation.Token).ConfigureAwait(false);
    }

    /// <summary>Runs one command. Every failure becomes a one-line message on stderr and exit code 2.</summary>
    internal static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            if (args.Length == 0 || args[0] is "-h" or "--help" or "/?")
            {
                Console.Out.WriteLine(Usage);
                return args.Length == 0 ? ExitError : ExitSame;
            }

            var command = args[0].ToLowerInvariant();
            if (command == "git-config")
            {
                return RunGitConfiguration(args);
            }

            var parsed = ParsedArgs.Parse(args, 1);
            return command switch
            {
                "patch" => RunPatch(parsed),
                "explain" => await RunExplainAsync(args, Console.Out, cancellationToken: cancellationToken).ConfigureAwait(false),
                "apply" => RunApply(parsed),
                "patch-view" => RunPatchView(parsed),
                "dir" => RunDirectory(parsed),
                "dir3" => RunDirectory3(parsed),
                "diff" => await RunDiffAsync(parsed, cancellationToken).ConfigureAwait(false),
                "log" => await RunLogAsync(parsed, cancellationToken).ConfigureAwait(false),
                "history" => RunHistory(parsed, cancellationToken),
                "info" => RunInfo(parsed),
                "merge" => RunMerge(parsed),
                "split-conflicts" => RunSplitConflicts(parsed),
                "sync" => RunSync(parsed),
                "table" => RunTable(parsed),
                "hex" => RunHex(parsed, Console.Out),
                "image" => RunImage(parsed),
                "resolve" => RunResolve(parsed),
                "snapshot" => RunSnapshot(parsed, cancellationToken),
                "run" => await RunRecipeAsync(parsed, cancellationToken).ConfigureAwait(false),
                "api" => RunApi(parsed),
                "plugins" => RunPlugins(parsed),
                "struct" => RunStructured(parsed),
                "semantic" => RunSemantic(parsed),
                "map" => await RunMapAsync(parsed, cancellationToken).ConfigureAwait(false),
                "mcp" => RunMcp(parsed),
                _ => Fail($"Unknown command '{args[0]}'. Run 'diffrapid --help'."),
            };
        }
        catch (OperationCanceledException)
        {
            return Fail("Cancelled.");
        }
        catch (Exception ex)
        {
            // Usage, file, format and data errors, and anything unexpected: the message only, never a stack trace.
            return Fail(ex.Message);
        }
    }
}
