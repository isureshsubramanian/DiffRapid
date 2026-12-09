using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using DiffRapid.Core.Folders;

namespace DiffRapid.Cli;

internal static partial class Program
{
    // snapshot create <folder> -o <file>   |   snapshot compare <snapshot> <folder> [--quick] [--json]
    private static int RunSnapshot(ParsedArgs args, CancellationToken cancellationToken)
    {
        var action = args.Positionals.Count > 0 ? args.Positionals[0].ToLowerInvariant() : string.Empty;
        var expected = action == "create" ? 2 : action == "compare" ? 3 : -1;
        if (expected < 0 || args.Positionals.Count != expected)
        {
            throw new UsageException("snapshot needs 'create <folder> -o <file>' or 'compare <snapshot> <folder>'.");
        }

        var options = FolderOptions(args, FolderCompareMethod.Hash);
        try
        {
            switch (action)
            {
                case "create":
                    return SnapshotCreate(args, options, cancellationToken);
                case "compare":
                    return SnapshotCompare(args, options, cancellationToken);
                default:
                    throw new UsageException($"Unknown snapshot action '{args.Positionals[0]}'. Use create or compare.");
            }
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException or InvalidDataException)
        {
            throw new UsageException(ex.Message);
        }
    }

    private static int SnapshotCreate(ParsedArgs args, FolderCompareOptions options, CancellationToken cancellationToken)
    {
        if (args.Value("output") is not { } output)
        {
            throw new UsageException("snapshot create needs -o <file> for the snapshot.");
        }

        var snapshot = FolderSnapshot.Create(args.Positionals[1], options, cancellationToken);
        snapshot.Save(output);
        Console.Error.WriteLine($"Snapshot of {snapshot.Entries.Count} file(s) written to {output}.");
        return ExitSame;
    }

    private static int SnapshotCompare(ParsedArgs args, FolderCompareOptions options, CancellationToken cancellationToken)
    {
        var snapshot = FolderSnapshot.Load(args.Positionals[1]);
        var comparison = snapshot.Compare(args.Positionals[2], options, args.Has("quick"), cancellationToken);
        if (args.Has("json"))
        {
            var json = new
            {
                kind = "snapshot",
                snapshot = new { label = snapshot.Label, createdUtc = snapshot.CreatedUtc.ToString("O", CultureInfo.InvariantCulture), files = snapshot.Entries.Count },
                identical = comparison.AreEqual,
                identicalFiles = comparison.IdenticalCount,
                changes = comparison.Changes.Select(c => new
                {
                    path = c.Path,
                    status = c.Status switch
                    {
                        FolderCompareStatus.Different => "changed",
                        FolderCompareStatus.LeftOnly => "removed",
                        _ => "added",
                    },
                }),
            };
            Console.Out.WriteLine(JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        }
        else
        {
            foreach (var change in comparison.Changes)
            {
                var marker = change.Status switch { FolderCompareStatus.Different => "M", FolderCompareStatus.LeftOnly => "<", _ => ">" };
                Console.Out.WriteLine(TerminalText.Escape($"{marker}  {change.Path}"));
            }

            var removed = comparison.Changes.Count(c => c.Status == FolderCompareStatus.LeftOnly);
            var added = comparison.Changes.Count(c => c.Status == FolderCompareStatus.RightOnly);
            var changed = comparison.Changes.Count - removed - added;
            Console.Out.WriteLine($"Identical: {comparison.IdenticalCount}, Changed: {changed}, Removed: {removed}, Added: {added}");
        }

        return comparison.AreEqual ? ExitSame : ExitDifferent;
    }
}
