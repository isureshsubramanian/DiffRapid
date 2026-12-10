using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiffRapid.Core.VersionControl;

namespace DiffRapid.Core.Git;

/// <summary>A file of a commit or of the working tree.</summary>
/// <param name="Path">The repository-relative path, with forward slashes.</param>
/// <param name="BlobId">The Git object identifier of its content; null for a working tree file.</param>
public sealed record GitFile(string Path, string? BlobId);

public sealed partial class GitRepository
{
    /// <summary>Returns the full identifier of the commit a revision names.</summary>
    /// <exception cref="GitException">The revision is unknown.</exception>
    public async Task<string> ResolveCommitAsync(string revision, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(revision) || revision.StartsWith("-", StringComparison.Ordinal))
        {
            throw new ArgumentException("A commit revision is required.", nameof(revision));
        }

        var result = await Run(cancellationToken, "rev-parse", "--verify", "--end-of-options", revision + "^{commit}").ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new GitException(result.Error);
        }

        return result.Text.Trim();
    }

    /// <summary>Lists every file of a commit, or of the working tree (tracked and not ignored) when null.</summary>
    /// <param name="commit">A commit identifier from <see cref="ResolveCommitAsync"/>, or null.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    public async Task<IReadOnlyList<GitFile>> ListFilesAsync(string? commit, CancellationToken cancellationToken)
    {
        if (commit is null)
        {
            var paths = await ListPaths(cancellationToken, "ls-files", "-z", "--cached", "--others", "--exclude-standard").ConfigureAwait(false);
            return paths.Distinct(StringComparer.Ordinal)
                .Where(path => File.Exists(Path.Combine(Root, path)))
                .Select(path => new GitFile(path, null))
                .ToList();
        }

        RequireCommitIdentifier(commit);
        var records = await ListPaths(cancellationToken, "ls-tree", "-r", "-z", "--full-tree", commit).ConfigureAwait(false);
        var files = new List<GitFile>(records.Count);
        foreach (var record in records)
        {
            var tab = record.IndexOf('\t');
            if (tab < 0)
            {
                continue;
            }

            var fields = record.Substring(0, tab).Split(' ');
            if (fields.Length == 3 && fields[1] == "blob" && IsCommitIdentifier(fields[2]))
            {
                files.Add(new GitFile(record.Substring(tab + 1), fields[2]));
            }
        }

        return files;
    }

    /// <summary>
    /// Lists the paths that differ between a commit and a later commit, or the working tree when
    /// <paramref name="toCommit"/> is null. A rename appears as its old and its new path. For the working tree, a file
    /// whose time stamp changed but whose content did not can be listed too.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListChangedPathsAsync(string fromCommit, string? toCommit, CancellationToken cancellationToken)
    {
        RequireCommitIdentifier(fromCommit);
        if (toCommit is not null)
        {
            RequireCommitIdentifier(toCommit);
            return await ListPaths(cancellationToken, "diff-tree", "-r", "-z", "--no-renames", "--name-only", fromCommit, toCommit).ConfigureAwait(false);
        }

        // diff-index compares time stamps and sizes without reading files, so none of the repository's configured
        // filters (commands chosen by whoever made it) run.
        var tracked = await ListPaths(cancellationToken, "-c", "core.fsmonitor=false", "diff-index", "-z", "--no-renames", "--name-only", fromCommit, "--").ConfigureAwait(false);
        var untracked = await ListPaths(cancellationToken, "-c", "core.fsmonitor=false", "ls-files", "-z", "--others", "--exclude-standard").ConfigureAwait(false);
        return tracked.Concat(untracked).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Reads many blobs with two Git processes. Blobs larger than <paramref name="maxSize"/> bytes, and identifiers
    /// Git does not have, are left out of the result.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, byte[]>> ReadBlobsAsync(IEnumerable<string> blobIds, long maxSize, CancellationToken cancellationToken)
    {
        var ids = blobIds.Distinct(StringComparer.Ordinal).ToList();
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return blobs;
        }

        ids.ForEach(RequireCommitIdentifier);

        // Sizes first, so a very large file is never read.
        var sizes = await RunWithInput(ids, "--batch-check", cancellationToken).ConfigureAwait(false);
        var wanted = new List<string>();
        foreach (var line in Encoding.ASCII.GetString(sizes).Split('\n'))
        {
            var fields = line.Split(' ');
            if (fields.Length == 3 && fields[1] == "blob"
                && long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size <= maxSize)
            {
                wanted.Add(fields[0]);
            }
        }

        if (wanted.Count == 0)
        {
            return blobs;
        }

        // Per blob: "<id> blob <size>\n", the bytes, "\n".
        var output = await RunWithInput(wanted, "--batch", cancellationToken).ConfigureAwait(false);
        var position = 0;
        while (position < output.Length)
        {
            var end = Array.IndexOf(output, (byte)'\n', position);
            if (end < 0)
            {
                throw new GitException("unexpected cat-file output.");
            }

            var fields = Encoding.ASCII.GetString(output, position, end - position).Split(' ');
            if (fields.Length != 3 || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var length)
                || length > output.Length - end - 1)
            {
                throw new GitException("unexpected cat-file output.");
            }

            var content = new byte[length];
            Array.Copy(output, end + 1, content, 0, length);
            blobs[fields[0]] = content;
            position = end + 1 + length + 1;
        }

        return blobs;
    }

    private async Task<byte[]> RunWithInput(IReadOnlyList<string> ids, string mode, CancellationToken cancellationToken)
    {
        var input = Encoding.ASCII.GetBytes(string.Join("\n", ids) + "\n");
        var result = await ProcessRunner.RunAsync(_executable, Root, new[] { "cat-file", mode }, input,
            ProcessRunner.DefaultOutputLimit, Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.Output : throw new GitException(result.Error);
    }

    private async Task<List<string>> ListPaths(CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await Run(cancellationToken, arguments).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Text.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).ToList()
            : throw new GitException(result.Error);
    }

    private static void RequireCommitIdentifier(string value)
    {
        if (!IsCommitIdentifier(value))
        {
            throw new ArgumentException("A full Git object identifier is required.", nameof(value));
        }
    }
}
