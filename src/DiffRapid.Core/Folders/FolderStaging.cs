using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DiffRapid.Core.Git;
using DiffRapid.Core.IO;
using DiffRapid.Core.Plugins;

namespace DiffRapid.Core.Folders;

/// <summary>
/// A folder to compare: a real folder, or an archive or Git revision unpacked into a private temporary folder that is
/// deleted when this object is disposed. The temporary copy is only for reading; never copy or delete into it.
/// </summary>
public sealed class StagedFolder : IDisposable
{
    private readonly string? _temporaryRoot;

    internal StagedFolder(string path, string label, string? temporaryRoot)
    {
        Path = path;
        Label = label;
        _temporaryRoot = temporaryRoot;
    }

    /// <summary>The folder to hand to <see cref="FolderComparer"/>.</summary>
    public string Path { get; }

    /// <summary>What to show to people: the archive file, <c>folder@revision</c>, or the folder itself.</summary>
    public string Label { get; }

    /// <summary>True when <see cref="Path"/> is a temporary copy rather than the real folder.</summary>
    public bool IsTemporary => _temporaryRoot is not null;

    public void Dispose()
    {
        if (_temporaryRoot is null)
        {
            return;
        }

        try
        {
            if (Directory.Exists(_temporaryRoot))
            {
                Directory.Delete(_temporaryRoot, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left in the temp folder; the operating system's cleanup removes it eventually.
        }
    }
}

/// <summary>
/// Makes archives (<c>.zip</c>, <c>.nupkg</c>, <c>.vsix</c>, <c>.jar</c>, <c>.war</c>) and Git revisions of a folder
/// comparable as folders. The content is unpacked once into a temporary folder, within entry-count and size limits;
/// names that would leave the folder are refused, and links are written as plain files, never created as links.
/// </summary>
public static class FolderStaging
{
    /// <summary>Most bytes one archive entry may inflate to.</summary>
    public const long MaxEntryBytes = 128L * 1024 * 1024;

    /// <summary>Most bytes one archive may inflate to in all.</summary>
    public const long MaxTotalBytes = 1024L * 1024 * 1024;

    private static readonly string[] ArchiveExtensions = { ".zip", ".nupkg", ".vsix", ".jar", ".war", ".snupkg" };

    /// <summary>True when <paramref name="path"/> is an existing file with an archive extension.</summary>
    public static bool IsArchive(string path) =>
        File.Exists(path) && ArchiveExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Opens a path as a folder: an archive file is unpacked, a directory is used as it is.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The path is neither a directory nor an archive.</exception>
    /// <exception cref="InvalidDataException">The archive is damaged, has unsafe entry names, or exceeds the limits.</exception>
    public static StagedFolder Open(string path, CancellationToken cancellationToken = default) =>
        OpenIn(path, System.IO.Path.GetTempPath(), cancellationToken);

    // The same, unpacking below a chosen folder instead of the system temporary folder (tests check it stays clean).
    internal static StagedFolder OpenIn(string path, string temporaryParent, CancellationToken cancellationToken)
    {
        if (path is null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        if (Directory.Exists(path))
        {
            return new StagedFolder(path, path, null);
        }

        if (!IsArchive(path))
        {
            throw new DirectoryNotFoundException($"'{path}' is not a folder or a supported archive (zip, nupkg, vsix, jar, war).");
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Unpack(stream, path, temporaryParent, cancellationToken);
    }

    /// <summary>
    /// Opens a folder as it was at a Git revision of the repository that contains it.
    /// </summary>
    /// <exception cref="GitException">The folder is not in a Git repository, or the revision is unknown.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist at that revision.</exception>
    /// <summary>
    /// Splits <c>folder@revision</c> (for example <c>C:\repo\src@HEAD~1</c>) when the part before the last '@' is an
    /// existing folder and a revision follows. A path that exists as written is never split.
    /// </summary>
    public static bool TrySplitRevision(string spec, out string folder, out string revision)
    {
        folder = revision = string.Empty;
        if (string.IsNullOrWhiteSpace(spec) || Directory.Exists(spec) || File.Exists(spec))
        {
            return false;
        }

        var at = spec.LastIndexOf('@');
        if (at <= 0 || at == spec.Length - 1 || !Directory.Exists(spec.Substring(0, at)))
        {
            return false;
        }

        folder = spec.Substring(0, at);
        revision = spec.Substring(at + 1);
        return true;
    }

    /// <summary>Opens a folder, an archive, or <c>folder@revision</c> (see <see cref="TrySplitRevision"/>).</summary>
    public static async Task<StagedFolder> OpenSpecAsync(string spec, CancellationToken cancellationToken = default) =>
        TrySplitRevision(spec, out var folder, out var revision)
            ? await OpenRevisionAsync(folder, revision, cancellationToken).ConfigureAwait(false)
            : Open(spec, cancellationToken);

    public static async Task<StagedFolder> OpenRevisionAsync(string folderPath, string revision, CancellationToken cancellationToken = default)
    {
        var repository = GitRepository.Find(folderPath)
            ?? throw new GitException($"'{folderPath}' is not in a Git repository.");
        var bytes = await repository.ArchiveFolderAsync(revision, folderPath, cancellationToken).ConfigureAwait(false)
            ?? throw new DirectoryNotFoundException($"'{folderPath}' does not exist at '{revision}'.");
        using var stream = new MemoryStream(bytes, writable: false);
        return Unpack(stream, folderPath + "@" + revision, System.IO.Path.GetTempPath(), cancellationToken);
    }

    private static StagedFolder Unpack(Stream stream, string label, string temporaryParent, CancellationToken cancellationToken)
    {
        var temporaryRoot = System.IO.Path.Combine(temporaryParent, "DiffRapid-" + Guid.NewGuid().ToString("N"));
        var contents = System.IO.Path.Combine(temporaryRoot, "x");
        PrivateDirectory.Create(temporaryRoot);
        Directory.CreateDirectory(contents);
        try
        {
            using var archive = ZipReadBudget.Open(stream);
            var budget = new ZipReadBudget(MaxEntryBytes, MaxTotalBytes);
            var root = System.IO.Path.GetFullPath(contents);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in ZipReadBudget.Entries(archive))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith("/", StringComparison.Ordinal))
                {
                    // An explicit folder entry becomes an (empty) folder, so a folder that exists only there still shows.
                    var folderName = name.TrimEnd('/');
                    if (folderName.Length > 0)
                    {
                        CheckSegments(folderName);
                        Directory.CreateDirectory(SafeTarget(root, folderName));
                    }

                    continue;
                }

                CheckSegments(name);
                var target = SafeTarget(root, name);
                if (!seen.Add(target))
                {
                    throw new InvalidDataException($"The archive has two entries that share one file name here (differing only in case): '{name}'.");
                }

                // Every entry becomes a regular file, so a link entry is written as a small file holding its target
                // text; nothing is ever created as a link.
                var bytes = budget.Read(entry, cancellationToken)
                    ?? throw new InvalidDataException($"The archive entry '{name}' is larger than {MaxEntryBytes} bytes.");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, bytes);
                var time = entry.LastWriteTime.UtcDateTime;
                if (time.Year >= 1980)
                {
                    File.SetLastWriteTimeUtc(target, time);
                }
            }

            return new StagedFolder(root, label, temporaryRoot);
        }
        catch
        {
            try
            {
                Directory.Delete(temporaryRoot, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort.
            }

            throw;
        }
    }

    private const int MaxPathSegments = 64;
    private static readonly string[] ReservedNames =
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Names Windows would rewrite or treat as devices, and paths deep enough to be a way to create huge directory trees.
    private static void CheckSegments(string name)
    {
        var segments = name.Split('/');
        if (segments.Length > MaxPathSegments)
        {
            throw new InvalidDataException($"The archive entry '{name}' is nested more than {MaxPathSegments} folders deep.");
        }

        foreach (var segment in segments)
        {
            var stem = segment.Contains(".") ? segment.Substring(0, segment.IndexOf('.')) : segment;
            if (segment.Length == 0 || segment.EndsWith(".", StringComparison.Ordinal) || segment.EndsWith(" ", StringComparison.Ordinal)
                || Array.Exists(ReservedNames, r => string.Equals(r, stem.TrimEnd(' '), StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"The archive entry '{name}' has a name this system cannot store safely.");
            }
        }
    }

    // The unpacked path of an entry, refusing names that are rooted, climb out with "..", or are not valid on this system.
    private static string SafeTarget(string root, string name)
    {
        if (name.Length == 0 || name[0] == '/' || name.Contains(":") || name.Split('/').Any(s => s == ".." || s == "."))
        {
            throw new InvalidDataException($"The archive entry '{name}' has an unsafe name.");
        }

        string full;
        try
        {
            full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, name.Replace('/', System.IO.Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException($"The archive entry '{name}' has a name this system cannot store.", ex);
        }

        if (PathContainment.RelativeInside(root, full) is null)
        {
            throw new InvalidDataException($"The archive entry '{name}' would be written outside the folder.");
        }

        return full;
    }
}
