using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DiffRapid.Core.Folders;
using DiffRapid.Core.Text;

namespace DiffRapid.Cli;

internal static partial class Program
{
    private static int RunDirectory(ParsedArgs args)
    {
        var leftRevision = args.Value("left-rev");
        var rightRevision = args.Value("right-rev");
        IReadOnlyList<string> paths = args.Positionals;
        if (paths.Count == 1 && (leftRevision is null) != (rightRevision is null))
        {
            // One folder and one revision: the revision is compared with the folder as it is now.
            paths = new[] { paths[0], paths[0] };
        }

        if (paths.Count != 2)
        {
            throw new UsageException("dir needs two directories or archives (or one folder with --left-rev or --right-rev).");
        }

        using var leftFolder = OpenFolderSide(paths[0], leftRevision);
        using var rightFolder = OpenFolderSide(paths[1], rightRevision);
        var method = FolderMethod(args);
        var only = args.Value("only")?.ToLowerInvariant() ?? "all";
        if (only is not ("all" or "different" or "left" or "right"))
        {
            throw new UsageException($"Unknown --only value '{only}'.");
        }

        var reportPath = args.Value("report");
        var reportFormat = args.Value("report-format")?.ToLowerInvariant();
        if (reportPath is null && args.Has("report-format"))
        {
            throw new UsageException("--report-format requires --report <file>.");
        }

        if (reportPath is not null)
        {
            reportFormat ??= Path.GetExtension(reportPath).ToLowerInvariant() switch
            {
                ".html" or ".htm" => "html",
                ".csv" => "csv",
                _ => throw new UsageException("Use .html, .htm or .csv, or specify --report-format html|csv."),
            };
            if (reportFormat is not ("html" or "csv"))
            {
                throw new UsageException($"Unknown report format '{reportFormat}'.");
            }
        }

        var compareOptions = FolderOptions(args, method) with
        {
            DetectRenames = args.Has("renames") || args.Has("similarity"),
            RenameSimilarityThreshold = Similarity(args),
        };
        var comparison = FolderComparer.Compare(leftFolder.Path, rightFolder.Path, compareOptions);
        var result = comparison with
        {
            // Show the archive or revision, not the temporary folder it was unpacked into; "comparison" keeps the real
            // folders for anything that reads files (the HTML report with differences).
            LeftRoot = leftFolder.IsTemporary ? leftFolder.Label : Path.GetFullPath(leftFolder.Path),
            RightRoot = rightFolder.IsTemporary ? rightFolder.Label : Path.GetFullPath(rightFolder.Path),
        };
        if (args.Has("json"))
        {
            WriteFolderJson(result);
        }
        else
        {
            foreach (var item in result.Items)
            {
                if (item.Status is FolderCompareStatus.Identical or FolderCompareStatus.Skipped)
                {
                    continue;
                }

                var isRename = item.Status is FolderCompareStatus.Renamed or FolderCompareStatus.Moved;
                if (only == "left" && item.Status != FolderCompareStatus.LeftOnly ||
                    only == "right" && item.Status != FolderCompareStatus.RightOnly ||
                    only == "different" && !isRename && item.Status is not (FolderCompareStatus.Different or FolderCompareStatus.TypeConflict or FolderCompareStatus.Error))
                {
                    continue;
                }

                // Both files of a rename pair are listed; print the pair once, from its left file.
                if (isRename)
                {
                    if (item.Left.Exists)
                    {
                        Console.Out.WriteLine(TerminalText.Escape(RenameLine(item)));
                    }

                    continue;
                }

                var marker = item.Status switch
                {
                    FolderCompareStatus.LeftOnly => "<",
                    FolderCompareStatus.RightOnly => ">",
                    FolderCompareStatus.Different => "M",
                    _ => "!",
                };
                Console.Out.WriteLine(TerminalText.Escape($"{marker}  {item.RelativePath}" + (item.Error is null ? "" : $": {item.Error}")));
            }

            if (result.Root.Error is not null)
            {
                Console.Error.WriteLine(TerminalText.Escape(result.Root.Error));
            }

            Console.Out.WriteLine(string.Join(", ", result.Counts.Select(c => $"{c.Key}: {c.Value}")));
        }

        if (reportPath is not null)
        {
            var options = new FolderReportOptions
            {
                LeftRoot = leftFolder.Label,
                RightRoot = rightFolder.Label,
                GeneratedAt = DateTimeOffset.UtcNow,
                MethodLabel = method.ToString(),
                IncludeIdentical = args.Has("include-identical"),
            };
            // CSV keeps a byte order mark so spreadsheet apps read it as UTF-8.
            WriteText(reportPath, writer =>
            {
                if (reportFormat == "csv")
                {
                    FolderReportWriter.WriteCsv(result, options, writer);
                }
                else
                {
                    WriteFolderHtml(args, comparison, options, writer);
                }
            }, new UTF8Encoding(reportFormat == "csv"));
        }

        return result.Root.Status == FolderCompareStatus.Error ? ExitError :
            result.Root.Status is FolderCompareStatus.Identical or FolderCompareStatus.Skipped ? ExitSame : ExitDifferent;
    }

    // A folder, an archive file, or the folder as it was at a Git revision.
    private static StagedFolder OpenFolderSide(string path, string? revision)
    {
        try
        {
            return revision is not null
                ? FolderStaging.OpenRevisionAsync(path, revision).GetAwaiter().GetResult()
                : FolderStaging.Open(path);
        }
        catch (Exception ex) when (ex is System.IO.DirectoryNotFoundException or System.IO.InvalidDataException
            or DiffRapid.Core.Git.GitException)
        {
            throw new UsageException(ex.Message);
        }
    }

    private static FolderCompareMethod FolderMethod(ParsedArgs args) =>
        args.Value("method")?.ToLowerInvariant() switch
        {
            null or "full" => FolderCompareMethod.FullContents,
            "quick" => FolderCompareMethod.QuickContents,
            "binary" => FolderCompareMethod.BinaryContents,
            "date" => FolderCompareMethod.Date,
            "date-size" => FolderCompareMethod.DateAndSize,
            "size" => FolderCompareMethod.Size,
            "existence" => FolderCompareMethod.Existence,
            "hash" => FolderCompareMethod.Hash,
            var other => throw new UsageException($"Unknown method '{other}'."),
        };

    /// <summary>The folder options shared by dir and dir3.</summary>
    private static FolderCompareOptions FolderOptions(ParsedArgs args, FolderCompareMethod method) => new()
    {
        Method = method,
        Recursive = !args.Has("no-recurse"),
        IncludeFiles = args.Values("include"),
        ExcludeFiles = args.Values("exclude"),
        Filter = args.Value("filter-file") is { } filterPath
            ? FolderFilter.Parse(TextFileReader.ReadFile(filterPath).Text) : null,
        TextOptions = args.ToCompareOptions(),
    };

    private static double? Similarity(ParsedArgs args)
    {
        if (args.Value("similarity") is not { } text)
        {
            return null;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var similarity)
            || double.IsNaN(similarity)
            || similarity <= 0
            || similarity > 1)
        {
            throw new UsageException("--similarity needs a number above 0 and at most 1, such as 0.6.");
        }

        return similarity;
    }

    private static string RenameLine(FolderCompareItem item)
    {
        var line = $"R  {item.RelativePath} -> {item.CounterpartPath}";
        if (item.Similarity is < 1 and { } similarity)
        {
            line += string.Format(CultureInfo.InvariantCulture, " ({0:0}% similar)", similarity * 100);
        }

        return line;
    }
}
