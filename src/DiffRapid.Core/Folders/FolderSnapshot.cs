using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using DiffRapid.Core.IO;

namespace DiffRapid.Core.Folders;

/// <summary>One file in a <see cref="FolderSnapshot"/>.</summary>
/// <param name="Path">Relative path with forward slashes.</param>
/// <param name="Size">Length in bytes.</param>
/// <param name="LastWriteUtc">Last write time.</param>
/// <param name="Hash">xxHash64 of the contents as 16 lower-case hexadecimal digits.</param>
public sealed record SnapshotEntry(string Path, long Size, DateTime LastWriteUtc, string Hash);

/// <summary>A difference between a snapshot and a folder.</summary>
/// <param name="Path">Relative path.</param>
/// <param name="Status"><see cref="FolderCompareStatus.Different"/>, <see cref="FolderCompareStatus.LeftOnly"/> (in the snapshot, gone from the folder) or <see cref="FolderCompareStatus.RightOnly"/> (new in the folder).</param>
public sealed record SnapshotChange(string Path, FolderCompareStatus Status);

/// <summary>The result of comparing a folder with a snapshot.</summary>
/// <param name="Changes">Changed, removed and added files, ordered by path.</param>
/// <param name="IdenticalCount">Files that match the snapshot.</param>
public sealed record SnapshotComparison(IReadOnlyList<SnapshotChange> Changes, int IdenticalCount)
{
    /// <summary>True when the folder matches the snapshot.</summary>
    public bool AreEqual => Changes.Count == 0;
}

/// <summary>
/// A saved manifest of a folder's files (path, size, time and content hash), so the folder can be compared with its
/// earlier state later without keeping a copy of it. Which files are listed follows the same include, exclude, filter
/// and default-exclude rules as a folder comparison; links are not followed.
/// </summary>
public sealed class FolderSnapshot
{
    /// <summary>The manifest format written and read.</summary>
    public const int FormatVersion = 1;

    /// <summary>The most files a snapshot file may list when it is read.</summary>
    public const int MaxEntries = 5_000_000;

    /// <summary>The longest snapshot file read, in bytes.</summary>
    public const long MaxFileBytes = 1024L * 1024 * 1024;

    public FolderSnapshot(string label, DateTime createdUtc, IReadOnlyList<SnapshotEntry> entries)
    {
        Label = label ?? throw new ArgumentNullException(nameof(label));
        CreatedUtc = createdUtc;
        Entries = entries ?? throw new ArgumentNullException(nameof(entries));
    }

    /// <summary>What the snapshot was taken of, normally the folder's full path.</summary>
    public string Label { get; }

    public DateTime CreatedUtc { get; }

    /// <summary>The files, ordered by path.</summary>
    public IReadOnlyList<SnapshotEntry> Entries { get; }

    /// <summary>Lists and hashes the files of <paramref name="folder"/>.</summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static FolderSnapshot Create(string folder, FolderCompareOptions? options = null, CancellationToken cancellationToken = default)
    {
        var full = RequireFolder(folder);
        var entries = new List<SnapshotEntry>();
        foreach (var (relative, info) in Enumerate(full, options ?? new FolderCompareOptions(), cancellationToken))
        {
            entries.Add(new SnapshotEntry(relative, info.Length, info.LastWriteTimeUtc, Hex(XxHash64.ComputeFile(info.FullName, cancellationToken))));
        }

        return new FolderSnapshot(full, DateTime.UtcNow, entries);
    }

    /// <summary>
    /// Compares a folder with this snapshot. Files with a different size differ without being read; files of the
    /// same size are hashed, unless <paramref name="trustTimes"/> is set and their last write time is within
    /// the tolerance of <paramref name="options"/>, which then counts them as unchanged without reading them.
    /// </summary>
    public SnapshotComparison Compare(string folder, FolderCompareOptions? options = null, bool trustTimes = false, CancellationToken cancellationToken = default)
    {
        var full = RequireFolder(folder);
        options ??= new FolderCompareOptions();
        var comparer = options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var recorded = new Dictionary<string, SnapshotEntry>(comparer);
        foreach (var entry in Entries)
        {
            recorded[entry.Path] = entry;
        }

        var changes = new List<SnapshotChange>();
        var identical = 0;
        var seen = new HashSet<string>(comparer);
        foreach (var (relative, info) in Enumerate(full, options, cancellationToken))
        {
            seen.Add(relative);
            if (!recorded.TryGetValue(relative, out var entry))
            {
                changes.Add(new SnapshotChange(relative, FolderCompareStatus.RightOnly));
                continue;
            }

            var same = info.Length == entry.Size
                && (trustTimes && (info.LastWriteTimeUtc - entry.LastWriteUtc).Duration() <= options.TimeTolerance
                    || string.Equals(Hex(XxHash64.ComputeFile(info.FullName, cancellationToken)), entry.Hash, StringComparison.Ordinal));
            if (same)
            {
                identical++;
            }
            else
            {
                changes.Add(new SnapshotChange(relative, FolderCompareStatus.Different));
            }
        }

        foreach (var entry in Entries.Where(e => !seen.Contains(e.Path)))
        {
            changes.Add(new SnapshotChange(entry.Path, FolderCompareStatus.LeftOnly));
        }

        changes.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new SnapshotComparison(changes, identical);
    }

    /// <summary>Writes the snapshot as JSON through a temporary file, so a failed write leaves the old file alone.</summary>
    public void Save(string path) => AtomicFile.Write(path, stream => Write(stream));

    /// <summary>Writes the snapshot as indented JSON.</summary>
    public void Write(Stream stream)
    {
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteNumber("version", FormatVersion);
        json.WriteString("label", Label);
        json.WriteString("createdUtc", CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
        json.WriteStartArray("files");
        foreach (var entry in Entries)
        {
            json.WriteStartObject();
            json.WriteString("path", entry.Path);
            json.WriteNumber("size", entry.Size);
            json.WriteString("modifiedUtc", entry.LastWriteUtc.ToString("O", CultureInfo.InvariantCulture));
            json.WriteString("hash", entry.Hash);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    /// <summary>Reads a snapshot file.</summary>
    /// <exception cref="InvalidDataException">The file is not a snapshot, is from a newer format, or is too large.</exception>
    public static FolderSnapshot Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxFileBytes)
        {
            throw new InvalidDataException($"The snapshot file is longer than {MaxFileBytes} bytes.");
        }

        return Read(stream);
    }

    /// <summary>Reads a snapshot from JSON.</summary>
    /// <exception cref="InvalidDataException">The data is not a snapshot of a supported version.</exception>
    public static FolderSnapshot Read(Stream stream)
    {
        try
        {
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number)
            {
                throw new InvalidDataException("The file is not a DiffRapid folder snapshot.");
            }

            if (version.GetInt32() != FormatVersion)
            {
                throw new InvalidDataException($"The snapshot is format version {version.GetInt32()}; this DiffRapid reads version {FormatVersion}.");
            }

            var files = root.GetProperty("files");
            if (files.GetArrayLength() > MaxEntries)
            {
                throw new InvalidDataException($"The snapshot lists more than {MaxEntries} files.");
            }

            var entries = new List<SnapshotEntry>(files.GetArrayLength());
            foreach (var file in files.EnumerateArray())
            {
                var entryPath = file.GetProperty("path").GetString() ?? throw new InvalidDataException("A snapshot entry has no path.");
                if (entryPath.Length == 0 || entryPath.StartsWith("/", StringComparison.Ordinal) || entryPath.Split('/').Any(s => s == ".." || s == "."))
                {
                    throw new InvalidDataException($"The snapshot entry '{entryPath}' has an unsafe path.");
                }

                entries.Add(new SnapshotEntry(
                    entryPath,
                    file.GetProperty("size").GetInt64(),
                    DateTime.Parse(file.GetProperty("modifiedUtc").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime(),
                    file.GetProperty("hash").GetString() ?? string.Empty));
            }

            var label = root.TryGetProperty("label", out var l) ? l.GetString() ?? string.Empty : string.Empty;
            var created = root.TryGetProperty("createdUtc", out var c) && c.GetString() is { } text
                ? DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime()
                : DateTime.MinValue;
            return new FolderSnapshot(label, created, entries.OrderBy(e => e.Path, StringComparer.Ordinal).ToList());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The file is not a readable DiffRapid folder snapshot: " + ex.Message, ex);
        }
    }

    private static string RequireFolder(string folder)
    {
        if (folder is null)
        {
            throw new ArgumentNullException(nameof(folder));
        }

        var full = System.IO.Path.GetFullPath(folder);
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"'{folder}' is not a folder.");
        }

        return full;
    }

    private static string Hex(ulong hash) => hash.ToString("x16", CultureInfo.InvariantCulture);

    // The files a folder comparison would visit, in path order; folders and files the options leave out are skipped,
    // and links (which could lead outside the folder) are not followed.
    private static IEnumerable<(string Relative, FileInfo Info)> Enumerate(string root, FolderCompareOptions options, CancellationToken cancellationToken)
    {
        var includeFiles = FolderComparer.Mask.CompileAll(options.IncludeFiles, options.CaseSensitive);
        var excludeFiles = FolderComparer.Mask.CompileAll(options.ExcludeFiles, options.CaseSensitive);
        var includeFolders = FolderComparer.Mask.CompileAll(options.IncludeFolders, options.CaseSensitive);
        var excludeFolders = FolderComparer.Mask.CompileAll(options.ExcludeFolders, options.CaseSensitive);
        var names = options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        bool Filtered(string relative, bool isFolder)
        {
            var name = relative.Substring(relative.LastIndexOf('/') + 1);
            if (options.Filter is { } filter && !(isFolder ? filter.IsFolderIncluded(relative) : filter.IsFileIncluded(name)))
            {
                return true;
            }

            if (isFolder && options.DefaultExcludes && FolderComparer.NoiseFolders.Contains(name, names))
            {
                return true;
            }

            var include = isFolder ? includeFolders : includeFiles;
            var exclude = isFolder ? excludeFolders : excludeFiles;
            return (include.Length != 0 && !include.Any(m => m.Matches(relative, name))) || exclude.Any(m => m.Matches(relative, name));
        }

        var pending = new Stack<(string Full, string Relative)>();
        pending.Push((root, string.Empty));
        var files = new List<(string, FileInfo)>();
        while (pending.Count > 0)
        {
            var (full, relative) = pending.Pop();
            cancellationToken.ThrowIfCancellationRequested();
            var directory = new DirectoryInfo(full);
            foreach (var child in directory.EnumerateFileSystemInfos())
            {
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                var childRelative = relative.Length == 0 ? child.Name : relative + "/" + child.Name;
                if (child is DirectoryInfo folder)
                {
                    if (options.Recursive && !Filtered(childRelative, isFolder: true))
                    {
                        pending.Push((folder.FullName, childRelative));
                    }
                }
                else if (child is FileInfo file && !Filtered(childRelative, isFolder: false))
                {
                    files.Add((childRelative, file));
                }
            }
        }

        return files.OrderBy(f => f.Item1, StringComparer.Ordinal);
    }
}
