using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiffRapid.Core.Git;

namespace DiffRapid.Semantic.Changes;

/// <summary>
/// Builds a <see cref="ChangeMapResult"/> from a Git repository. Only project files and changed C# files are read,
/// and nothing is built. One instance remembers what it parsed, so building again is faster.
/// </summary>
public sealed class ChangeMapBuilder
{
    // Estimate: a larger C# or project file is generated; parsing it would cost more than it tells.
    private const long MaxFileSize = 2 * 1024 * 1024;

    // Estimate: enough for several large comparisons, a few tens of MB at most.
    private const int MaxCachedFiles = 2000;

    private readonly ConcurrentDictionary<string, IReadOnlyList<ApiSymbol>> _apiByBlob = new(StringComparer.Ordinal);

    /// <summary>Compares a revision with a later one, or with the working tree.</summary>
    /// <param name="repository">The repository to read.</param>
    /// <param name="from">The revision compared from.</param>
    /// <param name="to">The revision compared to; null for the working tree.</param>
    /// <param name="projectsReady">Receives the map before the public API has been read, which takes longer.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    public async Task<ChangeMapResult> BuildAsync(
        GitRepository repository,
        string from,
        string? to = null,
        IProgress<ChangeMapResult>? projectsReady = null,
        CancellationToken cancellationToken = default)
    {
        if (repository is null)
        {
            throw new ArgumentNullException(nameof(repository));
        }

        var fromCommit = await repository.ResolveCommitAsync(from, cancellationToken).ConfigureAwait(false);
        var toCommit = to is null ? null : await repository.ResolveCommitAsync(to, cancellationToken).ConfigureAwait(false);
        var notes = new List<string>();

        var oldList = repository.ListFilesAsync(fromCommit, cancellationToken);
        var newList = repository.ListFilesAsync(toCommit, cancellationToken);
        var changedList = repository.ListChangedPathsAsync(fromCommit, toCommit, cancellationToken);
        await Task.WhenAll(oldList, newList, changedList).ConfigureAwait(false);
        var oldFiles = (await oldList.ConfigureAwait(false)).ToDictionary(file => file.Path, StringComparer.Ordinal);
        var newFiles = (await newList.ConfigureAwait(false)).ToDictionary(file => file.Path, StringComparer.Ordinal);
        var changed = await changedList.ConfigureAwait(false);

        var oldSide = await ReadSideAsync(repository, oldFiles, notes, cancellationToken).ConfigureAwait(false);
        var newSide = await ReadSideAsync(repository, newFiles, notes, cancellationToken).ConfigureAwait(false);

        var links = CompareLinks(oldSide, newSide);
        var packages = ComparePackages(oldSide, newSide);

        var filesByProject = new Dictionary<string, int>(StringComparer.Ordinal);
        var changedFiles = new List<ChangedFile>();
        foreach (var path in changed)
        {
            var project = newFiles.ContainsKey(path) ? newSide.OwnerOf(path) : oldSide.OwnerOf(path);
            changedFiles.Add(new ChangedFile(
                path,
                !oldFiles.ContainsKey(path) ? ChangeStatus.Added : !newFiles.ContainsKey(path) ? ChangeStatus.Removed : ChangeStatus.Changed,
                project));
            if (project is not null)
            {
                filesByProject[project] = filesByProject.TryGetValue(project, out var count) ? count + 1 : 1;
            }
        }

        var noApi = new Dictionary<string, List<SourceApiChange>>(StringComparer.Ordinal);
        projectsReady?.Report(Result(noApi));

        var api = await CompareApiAsync(repository, changed, oldFiles, newFiles, oldSide, newSide, notes, cancellationToken)
            .ConfigureAwait(false);
        return Result(api);

        ChangeMapResult Result(Dictionary<string, List<SourceApiChange>> apiChanges)
        {
            var touched = new HashSet<string>(packages.Select(package => package.Project), StringComparer.Ordinal);
            touched.UnionWith(links.Where(link => link.Status != ChangeStatus.Unchanged).Select(link => link.From));
            var projects = oldSide.Projects.Keys.Union(newSide.Projects.Keys, StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path =>
                {
                    filesByProject.TryGetValue(path, out var fileCount);
                    var status = !oldSide.Projects.ContainsKey(path) ? ChangeStatus.Added
                        : !newSide.Projects.ContainsKey(path) ? ChangeStatus.Removed
                        : fileCount > 0 || touched.Contains(path) ? ChangeStatus.Changed
                        : ChangeStatus.Unchanged;
                    return new ProjectNode(
                        path,
                        Path.GetFileNameWithoutExtension(path),
                        status,
                        fileCount,
                        apiChanges.TryGetValue(path, out var list) ? list : new List<SourceApiChange>());
                })
                .ToList();
            return new ChangeMapResult(fromCommit, toCommit, projects, links, packages, changed.Count, changedFiles, notes.Distinct().ToList());
        }
    }

    /// <summary>The projects of one side, with their references resolved.</summary>
    private sealed class Side
    {
        public Dictionary<string, Project> Projects { get; } = new(StringComparer.Ordinal);

        // Folder ("" for the root) to the project that owns the files in it.
        public Dictionary<string, string> Folders { get; } = new(StringComparer.Ordinal);

        /// <summary>The project in the nearest folder above a file, or null.</summary>
        public string? OwnerOf(string path)
        {
            for (var folder = Folder(path); ; folder = Folder(folder))
            {
                if (Folders.TryGetValue(folder, out var project))
                {
                    return project;
                }

                if (folder.Length == 0)
                {
                    return null;
                }
            }
        }
    }

    private sealed record Project(HashSet<string> References, Dictionary<string, string?> Packages);

    private static string Folder(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path.Substring(0, slash);
    }

    private static string FileName(string path) => path.Substring(path.LastIndexOf('/') + 1);

    private static bool IsProject(string path) =>
        path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase);

    private static bool IsSharedProps(string path) =>
        FileName(path).Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)
        || FileName(path).Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase);

    private async Task<Side> ReadSideAsync(
        GitRepository repository,
        Dictionary<string, GitFile> files,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var wanted = files.Values.Where(file => IsProject(file.Path) || IsSharedProps(file.Path)).ToList();
        var texts = await ReadTextsAsync(repository, wanted, notes, cancellationToken).ConfigureAwait(false);
        var parsed = new Dictionary<string, ProjectFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in texts)
        {
            if (ProjectFile.Parse(pair.Value) is { } file)
            {
                parsed[pair.Key] = file;
            }
            else
            {
                notes.Add($"{pair.Key} is not valid XML; its references are not shown.");
            }
        }

        var side = new Side();
        foreach (var path in wanted.Select(file => file.Path).Where(IsProject).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var folder = Folder(path);
            if (!side.Folders.ContainsKey(folder))
            {
                side.Folders[folder] = path;
            }

            var project = new Project(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase));
            side.Projects[path] = project;
            var build = Nearest(parsed, folder, "Directory.Build.props");
            var central = Nearest(parsed, folder, "Directory.Packages.props");
            parsed.TryGetValue(path, out var own);
            foreach (var source in new[] { (File: build?.File, Folder: build?.Folder ?? string.Empty), (File: own, Folder: folder) })
            {
                if (source.File is null)
                {
                    continue;
                }

                foreach (var reference in source.File.ProjectReferences)
                {
                    if (Resolve(source.Folder, reference) is { } target)
                    {
                        project.References.Add(target);
                    }
                    else
                    {
                        notes.Add($"{path}: the project reference '{reference}' could not be followed.");
                    }
                }

                foreach (var package in source.File.PackageReferences)
                {
                    project.Packages[package.Key] = package.Value
                        ?? (central is { } c && c.File.PackageVersions.TryGetValue(package.Key, out var version) ? version : null);
                }
            }
        }

        return side;
    }

    private static (ProjectFile File, string Folder)? Nearest(Dictionary<string, ProjectFile> parsed, string folder, string name)
    {
        for (var current = folder; ; current = Folder(current))
        {
            if (parsed.TryGetValue(current.Length == 0 ? name : current + "/" + name, out var file))
            {
                return (file, current);
            }

            if (current.Length == 0)
            {
                return null;
            }
        }
    }

    // A reference relative to a folder, as a repository path; null when it leaves the repository or uses a property.
    private static string? Resolve(string folder, string reference)
    {
        var text = reference.Replace('\\', '/').Replace("$(MSBuildThisFileDirectory)", string.Empty);
        if (text.IndexOf("$(", StringComparison.Ordinal) >= 0 || text.StartsWith("/", StringComparison.Ordinal))
        {
            return null;
        }

        var parts = folder.Length == 0 ? new List<string>() : folder.Split('/').ToList();
        foreach (var part in text.Split('/'))
        {
            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part.Length > 0 && part != ".")
            {
                parts.Add(part);
            }
        }

        return string.Join("/", parts);
    }

    private static List<ProjectLink> CompareLinks(Side oldSide, Side newSide)
    {
        static HashSet<(string From, string To)> Links(Side side) =>
            new(side.Projects.SelectMany(project => project.Value.References.Select(to => (project.Key, to))));

        var before = Links(oldSide);
        var after = Links(newSide);
        return before.Union(after)
            .OrderBy(link => link.From, StringComparer.OrdinalIgnoreCase)
            .ThenBy(link => link.To, StringComparer.OrdinalIgnoreCase)
            .Select(link => new ProjectLink(link.From, link.To,
                !before.Contains(link) ? ChangeStatus.Added
                : !after.Contains(link) ? ChangeStatus.Removed
                : ChangeStatus.Unchanged))
            .ToList();
    }

    private static List<PackageChange> ComparePackages(Side oldSide, Side newSide)
    {
        var changes = new List<PackageChange>();
        var none = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in oldSide.Projects.Keys.Union(newSide.Projects.Keys, StringComparer.Ordinal).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var before = oldSide.Projects.TryGetValue(path, out var oldProject) ? oldProject.Packages : none;
            var after = newSide.Projects.TryGetValue(path, out var newProject) ? newProject.Packages : none;
            foreach (var name in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                var had = before.TryGetValue(name, out var oldVersion);
                var has = after.TryGetValue(name, out var newVersion);
                if (!had)
                {
                    changes.Add(new PackageChange(path, name, ChangeStatus.Added, null, newVersion));
                }
                else if (!has)
                {
                    changes.Add(new PackageChange(path, name, ChangeStatus.Removed, oldVersion, null));
                }
                else if (!string.Equals(oldVersion, newVersion, StringComparison.OrdinalIgnoreCase))
                {
                    changes.Add(new PackageChange(path, name, ChangeStatus.Changed, oldVersion, newVersion));
                }
            }
        }

        return changes;
    }

    private async Task<Dictionary<string, List<SourceApiChange>>> CompareApiAsync(
        GitRepository repository,
        IReadOnlyList<string> changed,
        Dictionary<string, GitFile> oldFiles,
        Dictionary<string, GitFile> newFiles,
        Side oldSide,
        Side newSide,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var sources = changed.Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();

        // Files are merged per project before comparing, so a member moved to another file is not a change.
        var before = await ReadApiAsync(repository, sources, oldFiles, oldSide, notes, cancellationToken).ConfigureAwait(false);
        var after = await ReadApiAsync(repository, sources, newFiles, newSide, notes, cancellationToken).ConfigureAwait(false);

        var result = new Dictionary<string, List<SourceApiChange>>(StringComparer.Ordinal);
        var empty = new Dictionary<string, List<(ApiSymbol Symbol, string File)>>(StringComparer.Ordinal);

        // A project that was added or removed as a whole is shown as such, without listing every member.
        foreach (var project in before.Keys.Union(after.Keys, StringComparer.Ordinal))
        {
            if (!oldSide.Projects.ContainsKey(project) || !newSide.Projects.ContainsKey(project))
            {
                continue;
            }

            var changes = Compare(
                before.TryGetValue(project, out var oldApi) ? oldApi : empty,
                after.TryGetValue(project, out var newApi) ? newApi : empty);
            if (changes.Count > 0)
            {
                result[project] = changes;
            }
        }

        return result;
    }

    private static List<SourceApiChange> Compare(
        Dictionary<string, List<(ApiSymbol Symbol, string File)>> before,
        Dictionary<string, List<(ApiSymbol Symbol, string File)>> after)
    {
        static string Declarations(List<(ApiSymbol Symbol, string File)> parts) =>
            string.Join(" | ", parts.Select(part => part.Symbol.Declaration).Distinct().OrderBy(d => d, StringComparer.Ordinal));

        var changes = new List<SourceApiChange>();
        foreach (var pair in before)
        {
            var (symbol, file) = pair.Value[0];
            if (after.TryGetValue(pair.Key, out var now))
            {
                var was = Declarations(pair.Value);
                var isNow = Declarations(now);
                if (was != isNow)
                {
                    changes.Add(new SourceApiChange(ChangeStatus.Changed, true, symbol.Name, was, isNow, now[0].File, now[0].Symbol.Line));
                }
            }

            // A partial type may still be declared in a file that did not change; only its members are reported.
            // Members of a removed type are covered by the type.
            else if (!symbol.IsPartialType && !(symbol.ParentKey is { } parent && before.TryGetValue(parent, out var type)
                && !after.ContainsKey(parent) && !type[0].Symbol.IsPartialType))
            {
                changes.Add(new SourceApiChange(ChangeStatus.Removed, true, symbol.Name, Declarations(pair.Value), null, file, symbol.Line));
            }
        }

        foreach (var pair in after.Where(pair => !before.ContainsKey(pair.Key)))
        {
            var (symbol, file) = pair.Value[0];
            var parentIsNew = symbol.ParentKey is { } parent && after.TryGetValue(parent, out var type)
                && !before.ContainsKey(parent) && !type[0].Symbol.IsPartialType;
            if (!symbol.IsPartialType && !parentIsNew)
            {
                changes.Add(new SourceApiChange(ChangeStatus.Added, symbol.MustBeImplemented, symbol.Name, null, Declarations(pair.Value), file, symbol.Line));
            }
        }

        return changes
            .OrderByDescending(change => change.IsBreaking)
            .ThenBy(change => change.Name, StringComparer.Ordinal)
            .ToList();
    }

    // Project to symbol key to the declarations of that symbol.
    private async Task<Dictionary<string, Dictionary<string, List<(ApiSymbol Symbol, string File)>>>> ReadApiAsync(
        GitRepository repository,
        IReadOnlyList<string> paths,
        Dictionary<string, GitFile> files,
        Side side,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var wanted = paths.Where(path => files.ContainsKey(path) && side.OwnerOf(path) is not null).Select(path => files[path]).ToList();
        var uncached = wanted.Where(file => file.BlobId is null || !_apiByBlob.ContainsKey(file.BlobId)).ToList();
        var texts = await ReadTextsAsync(repository, uncached, notes, cancellationToken).ConfigureAwait(false);
        var parsed = new ConcurrentDictionary<string, IReadOnlyList<ApiSymbol>>(StringComparer.Ordinal);
        await Task.Run(() => Parallel.ForEach(
            texts,
            new ParallelOptions { CancellationToken = cancellationToken },
            pair => parsed[pair.Key] = SourceApi.Read(pair.Value, cancellationToken)), cancellationToken).ConfigureAwait(false);

        var result = new Dictionary<string, Dictionary<string, List<(ApiSymbol, string)>>>(StringComparer.Ordinal);
        foreach (var file in wanted)
        {
            if (parsed.TryGetValue(file.Path, out var symbols))
            {
                if (file.BlobId is not null && _apiByBlob.Count < MaxCachedFiles)
                {
                    _apiByBlob[file.BlobId] = symbols;
                }
            }
            else if (file.BlobId is null || !_apiByBlob.TryGetValue(file.BlobId, out symbols))
            {
                continue;
            }

            var project = side.OwnerOf(file.Path)!;
            if (!result.TryGetValue(project, out var api))
            {
                result[project] = api = new Dictionary<string, List<(ApiSymbol, string)>>(StringComparer.Ordinal);
            }

            foreach (var symbol in symbols)
            {
                if (!api.TryGetValue(symbol.Key, out var parts))
                {
                    api[symbol.Key] = parts = new List<(ApiSymbol, string)>();
                }

                parts.Add((symbol, file.Path));
            }
        }

        return result;
    }

    // Path to text. Files over the size limit are noted and left out.
    private static async Task<Dictionary<string, string>> ReadTextsAsync(
        GitRepository repository,
        IReadOnlyList<GitFile> files,
        List<string> notes,
        CancellationToken cancellationToken)
    {
        var blobs = await repository
            .ReadBlobsAsync(files.Where(file => file.BlobId is not null).Select(file => file.BlobId!), MaxFileSize, cancellationToken)
            .ConfigureAwait(false);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.BlobId is not null)
            {
                if (blobs.TryGetValue(file.BlobId, out var content))
                {
                    texts[file.Path] = Decode(content);
                }
                else
                {
                    notes.Add($"{file.Path} was skipped: it is larger than {MaxFileSize / (1024 * 1024)} MB or could not be read.");
                }

                continue;
            }

            try
            {
                var info = new FileInfo(Path.Combine(repository.Root, file.Path));

                // A link could point anywhere on the disk.
                if (info.Length > MaxFileSize || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    notes.Add($"{file.Path} was skipped: it is a link or larger than {MaxFileSize / (1024 * 1024)} MB.");
                    continue;
                }

                texts[file.Path] = Decode(File.ReadAllBytes(info.FullName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notes.Add($"{file.Path} could not be read.");
            }
        }

        return texts;
    }

    private static string Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
