using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DiffRapid.Core.Comparison;
using DiffRapid.Core.IO;

namespace DiffRapid.Core.Output;

/// <summary>
/// A comparison saved to a small JSON file, to reopen later or share: the two paths, and for a file comparison the
/// review comments and the lines matched by hand. Relative paths in the file are read relative to the file's folder.
/// </summary>
public sealed class ComparisonSession
{
    /// <summary>The format version written and read.</summary>
    public const int FormatVersion = 1;

    private const long MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxItems = 10_000;

    public ComparisonSession(bool isFolder, string left, string right, IReadOnlyList<ReviewComment>? comments = null, IReadOnlyList<LineAnchor>? anchors = null)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            throw new ArgumentException("A session needs two paths.");
        }

        IsFolder = isFolder;
        Left = left;
        Right = right;
        Comments = comments ?? Array.Empty<ReviewComment>();
        Anchors = anchors ?? Array.Empty<LineAnchor>();
    }

    /// <summary>True for two folders, false for two files.</summary>
    public bool IsFolder { get; }

    public string Left { get; }

    public string Right { get; }

    public IReadOnlyList<ReviewComment> Comments { get; }

    public IReadOnlyList<LineAnchor> Anchors { get; }

    /// <summary>Writes the session through a temporary file, so a failed write leaves the old file alone.</summary>
    // A side inside the session file's own folder is written relative to it, so the file carries no user or machine
    // names and still opens when the folder is moved or shared; a side elsewhere stays absolute.
    public void Save(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string Shorten(string side) =>
            Path.IsPathRooted(side) && IO.PathContainment.RelativeInside(folder, Path.GetFullPath(side)) is { } relative ? relative.Replace((char)92, '/') : side;
        AtomicFile.Write(path, stream => Write(stream, Shorten(Left), Shorten(Right)));
    }

    public void Write(Stream stream) => Write(stream, Left, Right);

    private void Write(Stream stream, string left, string right)
    {
        using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        json.WriteStartObject();
        json.WriteNumber("version", FormatVersion);
        json.WriteString("kind", IsFolder ? "folder" : "file");
        json.WriteString("left", left);
        json.WriteString("right", right);
        json.WriteStartArray("comments");
        foreach (var comment in Comments)
        {
            json.WriteStartObject();
            json.WriteString("side", comment.Side == ReviewSide.Left ? "left" : "right");
            json.WriteNumber("line", comment.Line);
            json.WriteString("text", comment.Text);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("anchors");
        foreach (var anchor in Anchors)
        {
            json.WriteStartObject();
            json.WriteNumber("left", anchor.LeftLine + 1);
            json.WriteNumber("right", anchor.RightLine + 1);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    /// <summary>Reads a session file; relative paths are made absolute against the file's folder.</summary>
    /// <exception cref="InvalidDataException">The file is not a session, is from a newer version, or is invalid.</exception>
    public static ComparisonSession Load(string path)
    {
        var full = Path.GetFullPath(path);
        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxFileBytes)
        {
            throw new InvalidDataException("The session file is too large.");
        }

        return Read(stream, Path.GetDirectoryName(full));
    }

    public static ComparisonSession Read(Stream stream, string? baseFolder = null)
    {
        try
        {
            using var document = JsonDocument.Parse(Folders.BoundedRead.ReadAll(stream, MaxFileBytes, "session"));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number)
            {
                throw new InvalidDataException("The file is not a DiffRapid session.");
            }

            if (version.GetInt32() != FormatVersion)
            {
                throw new InvalidDataException($"The session is format version {version.GetInt32()}; this DiffRapid reads version {FormatVersion}.");
            }

            var kind = root.GetProperty("kind").GetString();
            if (kind is not ("file" or "folder"))
            {
                throw new InvalidDataException("The session's kind must be \"file\" or \"folder\".");
            }

            var left = Resolve(root.GetProperty("left").GetString(), baseFolder);
            var right = Resolve(root.GetProperty("right").GetString(), baseFolder);
            var comments = new List<ReviewComment>();
            if (root.TryGetProperty("comments", out var commentList))
            {
                CheckCount(commentList);
                foreach (var item in commentList.EnumerateArray())
                {
                    var side = item.GetProperty("side").GetString();
                    var line = item.GetProperty("line").GetInt32();
                    var text = item.GetProperty("text").GetString();
                    if (side is not ("left" or "right") || line < 1 || string.IsNullOrWhiteSpace(text))
                    {
                        throw new InvalidDataException("A review comment in the session is not valid.");
                    }

                    comments.Add(new ReviewComment(side == "left" ? ReviewSide.Left : ReviewSide.Right, line, text!));
                }
            }

            var anchors = new List<LineAnchor>();
            if (root.TryGetProperty("anchors", out var anchorList))
            {
                CheckCount(anchorList);
                var previous = new LineAnchor(-1, -1);
                foreach (var item in anchorList.EnumerateArray())
                {
                    var anchor = new LineAnchor(item.GetProperty("left").GetInt32() - 1, item.GetProperty("right").GetInt32() - 1);
                    if (anchor.LeftLine <= previous.LeftLine || anchor.RightLine <= previous.RightLine)
                    {
                        throw new InvalidDataException("The aligned lines in the session are not in increasing order.");
                    }

                    anchors.Add(anchor);
                    previous = anchor;
                }
            }

            return new ComparisonSession(kind == "folder", left, right, comments, anchors);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The file is not a valid DiffRapid session: " + ex.Message, ex);
        }
    }

    private static void CheckCount(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaxItems)
        {
            throw new InvalidDataException($"A list in the session is missing or longer than {MaxItems} items.");
        }
    }

    private static string Resolve(string? path, string? baseFolder)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidDataException("The session has an empty path.");
        }

        // Network (UNC) and device paths would make opening the session reach out to another machine or a device
        // before anyone has seen the path.
        if (path!.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The session refers to a network or device path, which is not opened.");
        }

        if (baseFolder is null || Path.IsPathRooted(path))
        {
            return path;
        }

        // A relative path may climb out of the session file's folder (a session saved beside its sibling folders); the
        // caller sees the resolved path and decides, as Visual Studio does by asking before it opens paths outside the folder.
        return Path.GetFullPath(Path.Combine(baseFolder, path));
    }
}
