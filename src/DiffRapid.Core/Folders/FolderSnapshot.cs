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
    public const int MaxEntries = 500_000;

    /// <summary>The longest snapshot file read, in bytes.</summary>
    public const long MaxFileBytes = 128L * 1024 * 1024;

    /// <summary>The longest entry path read, in characters.</summary>
    public const int MaxPathLength = 4096;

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
            entries.Add(new SnapshotEntry(relative, info.Length, info.LastWriteTimeUtc, HashOf(info, cancellationToken)));
        }

        return new FolderSnapshot(System.IO.Path.GetFileName(full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)) is { Length: > 0 } leaf ? leaf : "snapshot", DateTime.UtcNow, entries);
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
        var filtered = CreateFilter(options);
        foreach (var entry in Entries.Where(e => !IsFilteredOut(filtered, e.Path, options.Recursive)))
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
                    || string.Equals(HashOf(info, cancellationToken), entry.Hash, StringComparison.Ordinal));
            if (same)
            {
                identical++;
            }
            else
            {
                changes.Add(new SnapshotChange(relative, FolderCompareStatus.Different));
            }
        }

        foreach (var entry in recorded.Values.Where(e => !seen.Contains(e.Path)))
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
        return Read(stream);
    }

    /// <summary>Reads a snapshot from JSON, at most <see cref="MaxFileBytes"/> of it.</summary>
    /// <exception cref="InvalidDataException">The data is not a snapshot of a supported version, or is too large.</exception>
    public static FolderSnapshot Read(Stream stream)
    {
        var data = BoundedRead.ReadAll(stream, MaxFileBytes, "snapshot");
        try
        {
            return Parse(data);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The file is not a readable DiffRapid folder snapshot: " + ex.Message, ex);
        }
    }

    // Walks the JSON token by token: nothing is indexed up front, parts this format does not use are skipped without
    // being kept, and the entry count, path length and nesting are checked as they are met.
    private static FolderSnapshot Parse(byte[] data)
    {
        var reader = new Utf8JsonReader(data, new JsonReaderOptions { MaxDepth = 16 });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidDataException("The file is not a DiffRapid folder snapshot.");
        }

        int? version = null;
        var label = string.Empty;
        var created = DateTime.MinValue;
        List<SnapshotEntry>? entries = null;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString();
            reader.Read();
            switch (name)
            {
                case "version" when reader.TokenType == JsonTokenType.Number:
                    version = reader.GetInt32();
                    if (version != FormatVersion)
                    {
                        throw new InvalidDataException($"The snapshot is format version {version}; this DiffRapid reads version {FormatVersion}.");
                    }

                    break;
                case "label" when reader.TokenType == JsonTokenType.String:
                    label = reader.GetString() ?? string.Empty;
                    break;
                case "createdUtc" when reader.TokenType == JsonTokenType.String:
                    created = DateTime.Parse(reader.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                    break;
                case "files" when reader.TokenType == JsonTokenType.StartArray:
                    entries = ReadEntries(ref reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        if (version is null)
        {
            throw new InvalidDataException("The file is not a DiffRapid folder snapshot.");
        }

        if (entries is null)
        {
            throw new InvalidDataException("The snapshot has no list of files.");
        }

        return new FolderSnapshot(label, created, entries.OrderBy(e => e.Path, StringComparer.Ordinal).ToList());
    }

    private static List<SnapshotEntry> ReadEntries(ref Utf8JsonReader reader)
    {
        var entries = new List<SnapshotEntry>();
        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
        {
            if (entries.Count >= MaxEntries)
            {
                throw new InvalidDataException($"The snapshot lists more than {MaxEntries} files.");
            }

            string? path = null, hash = null, modified = null;
            long? size = null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var field = reader.GetString();
                reader.Read();
                switch (field)
                {
                    case "path" when reader.TokenType == JsonTokenType.String:
                        path = reader.GetString();
                        break;
                    case "hash" when reader.TokenType == JsonTokenType.String:
                        hash = reader.GetString();
                        break;
                    case "modifiedUtc" when reader.TokenType == JsonTokenType.String:
                        modified = reader.GetString();
                        break;
                    case "size" when reader.TokenType == JsonTokenType.Number:
                        size = reader.GetInt64();
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            if (path is null || size is null || modified is null)
            {
                throw new InvalidDataException("A snapshot entry is missing its path, size or time.");
            }

            if (path.Length == 0 || path.Length > MaxPathLength || path.StartsWith("/", StringComparison.Ordinal) || path.Split('/').Any(s => s == ".." || s == "."))
            {
                throw new InvalidDataException($"The snapshot entry '{(path.Length > 80 ? path.Substring(0, 80) + "…" : path)}' has an unsafe path.");
            }

            entries.Add(new SnapshotEntry(
                path,
                size.Value,
                DateTime.Parse(modified, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime(),
                hash ?? string.Empty));
        }

        return entries;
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

    // True when the options leave the recorded path out of the comparison: the file itself, or a folder above it.
    private static bool IsFilteredOut(Func<string, bool, bool> filtered, string path, bool recursive)
    {
        var parts = path.Split('/');
        var prefix = string.Empty;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            prefix = prefix.Length == 0 ? parts[i] : prefix + "/" + parts[i];
            if (!recursive || filtered(prefix, true))
            {
                return true;
            }
        }

        return filtered(path, false);
    }

    // An empty file needs no reading, and a file that reports no length (a named pipe, a device) is never opened, since
    // opening a pipe nobody writes to would block without ever seeing the cancellation token.
    private static string HashOf(FileInfo info, CancellationToken cancellationToken) =>
        Hex(info.Length == 0 ? XxHash64.Compute(new byte[0]) : XxHash64.ComputeFile(info.FullName, cancellationToken));
    // The files a folder comparison would visit, in path order; folders and files the options leave out are skipped,
    private static Func<string, bool, bool> CreateFilter(FolderCompareOptions options)
    {
        var includeFiles = FolderComparer.Mask.CompileAll(options.IncludeFiles, options.CaseSensitive);
        var excludeFiles = FolderComparer.Mask.CompileAll(options.ExcludeFiles, options.CaseSensitive);
        var includeFolders = FolderComparer.Mask.CompileAll(options.IncludeFolders, options.CaseSensitive);
        var excludeFolders = FolderComparer.Mask.CompileAll(options.ExcludeFolders, options.CaseSensitive);
        var names = options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        return (relative, isFolder) =>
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
        };
    }

    // The files a folder comparison would visit, in path order; folders and files the options leave out are skipped,
    // and links (which could lead outside the folder) are not followed.
    private static IEnumerable<(string Relative, FileInfo Info)> Enumerate(string root, FolderCompareOptions options, CancellationToken cancellationToken)
    {
        var filtered = CreateFilter(options);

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
                    if (options.Recursive && !filtered(childRelative, true))
                    {
                        pending.Push((folder.FullName, childRelative));
                    }
                }
                else if (child is FileInfo file && !filtered(childRelative, false))
                {
                    files.Add((childRelative, file));
                }
            }
        }

        return files.OrderBy(f => f.Item1, StringComparer.Ordinal);
    }
}
