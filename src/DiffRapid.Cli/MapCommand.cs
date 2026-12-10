using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DiffRapid.Core.Git;
using DiffRapid.Semantic.Changes;

namespace DiffRapid.Cli;

internal static partial class Program
{
    // map <from> [<to>] [--dir <repo>] [--json]
    private static async Task<int> RunMapAsync(ParsedArgs args, CancellationToken cancellationToken)
    {
        if (args.Positionals.Count is < 1 or > 2)
        {
            throw new UsageException("map needs a revision to compare from, and optionally one to compare to.");
        }

        var folder = Path.GetFullPath(args.Value("dir") ?? ".");
        if (!Directory.Exists(folder) || GitRepository.Find(folder) is not { } repository)
        {
            throw new UsageException($"'{folder}' is not in a Git repository.");
        }

        var to = args.Positionals.Count > 1 ? args.Positionals[1] : null;
        var map = await new ChangeMapBuilder()
            .BuildAsync(repository, args.Positionals[0], to, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (args.Has("json"))
        {
            WriteMapJson(map);
        }
        else
        {
            WriteMapText(map);
        }

        return map.ChangedFiles == 0 ? ExitSame : ExitDifferent;
    }

    private static void WriteMapText(ChangeMapResult map)
    {
        static string Marker(ChangeStatus status) => status switch
        {
            ChangeStatus.Added => "+",
            ChangeStatus.Removed => "-",
            ChangeStatus.Changed => "~",
            _ => " ",
        };

        static void Line(string text) => Console.Out.WriteLine(TerminalText.Escape(text));

        var changed = map.Projects.Where(project => project.Status != ChangeStatus.Unchanged).ToList();
        foreach (var project in changed)
        {
            var breaking = project.BreakingChanges > 0 ? $", {project.BreakingChanges} breaking" : string.Empty;
            Line($"{Marker(project.Status)} {project.Name}  ({project.ChangedFiles} file(s){breaking})  {project.Path}");
            foreach (var link in map.Links.Where(link => link.From == project.Path && link.Status != ChangeStatus.Unchanged))
            {
                Line($"    {Marker(link.Status)} reference {link.To}");
            }

            foreach (var package in map.Packages.Where(package => package.Project == project.Path))
            {
                var version = package.Status == ChangeStatus.Changed
                    ? $"{package.OldVersion ?? "?"} -> {package.NewVersion ?? "?"}"
                    : package.NewVersion ?? package.OldVersion;
                Line($"    {Marker(package.Status)} package {package.Package} {version}".TrimEnd());
            }

            foreach (var change in project.ApiChanges)
            {
                Line($"    {Marker(change.Status)} {(change.IsBreaking ? "!" : " ")} {change.Name}  {change.File}:{change.Line}");
                if (change.Status == ChangeStatus.Changed)
                {
                    Line($"          was {change.OldDeclaration}");
                    Line($"          now {change.NewDeclaration}");
                }
            }
        }

        foreach (var note in map.Notes)
        {
            Console.Error.WriteLine(TerminalText.Escape("note: " + note));
        }

        Line($"Projects changed: {changed.Count} of {map.Projects.Count}, files changed: {map.ChangedFiles}, "
            + $"breaking API changes: {map.Projects.Sum(project => project.BreakingChanges)}");
    }

    private static void WriteMapJson(ChangeMapResult map)
    {
        static string Name(ChangeStatus status) => status.ToString().ToLowerInvariant();

        var json = new
        {
            version = 1,
            kind = "changeMap",
            from = map.From,
            to = map.To,
            changedFiles = map.ChangedFiles,
            projects = map.Projects.Select(project => new
            {
                path = project.Path,
                name = project.Name,
                status = Name(project.Status),
                changedFiles = project.ChangedFiles,
                apiChanges = project.ApiChanges.Select(change => new
                {
                    status = Name(change.Status),
                    breaking = change.IsBreaking,
                    name = change.Name,
                    before = change.OldDeclaration,
                    after = change.NewDeclaration,
                    file = change.File,
                    line = change.Line,
                }),
            }),
            references = map.Links.Select(link => new { from = link.From, to = link.To, status = Name(link.Status) }),
            packages = map.Packages.Select(package => new
            {
                project = package.Project,
                name = package.Package,
                status = Name(package.Status),
                before = package.OldVersion,
                after = package.NewVersion,
            }),
            notes = map.Notes,
        };
        Console.Out.WriteLine(JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
    }
}
