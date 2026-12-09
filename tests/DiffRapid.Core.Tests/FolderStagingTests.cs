using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DiffRapid.Core.Folders;
using DiffRapid.Core.Git;

namespace DiffRapid.Core.Tests;

public sealed class FolderStagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-staging-" + Guid.NewGuid().ToString("N"));

    public FolderStagingTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, true);
    }

    private string Zip(string name, params (string Entry, string Text)[] entries)
    {
        var path = Path.Combine(_root, name);
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open(), new UTF8Encoding(false));
            writer.Write(text);
        }

        return path;
    }

    [Fact]
    public void An_archive_is_unpacked_and_removed_on_dispose()
    {
        var zip = Zip("a.zip", ("src/a.txt", "hello"), ("b.txt", "world"));
        string path;
        using (var staged = FolderStaging.Open(zip))
        {
            path = staged.Path;
            Assert.True(staged.IsTemporary);
            Assert.Equal(zip, staged.Label);
            Assert.Equal("hello", File.ReadAllText(Path.Combine(path, "src", "a.txt")));
            Assert.Equal("world", File.ReadAllText(Path.Combine(path, "b.txt")));
        }

        Assert.False(Directory.Exists(path));
        Assert.True(File.Exists(zip));
    }

    [Fact]
    public void A_folder_is_used_as_it_is_and_never_deleted()
    {
        var folder = Path.Combine(_root, "plain");
        Directory.CreateDirectory(folder);
        using (var staged = FolderStaging.Open(folder))
        {
            Assert.False(staged.IsTemporary);
            Assert.Equal(folder, staged.Path);
        }

        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void Something_else_is_refused()
    {
        File.WriteAllText(Path.Combine(_root, "x.txt"), "not an archive");
        Assert.Throws<DirectoryNotFoundException>(() => FolderStaging.Open(Path.Combine(_root, "x.txt")));
        Assert.Throws<DirectoryNotFoundException>(() => FolderStaging.Open(Path.Combine(_root, "missing.zip")));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a/../../evil.txt")]
    [InlineData("/etc/evil.txt")]
    [InlineData("C:/evil.txt")]
    public void Entries_that_leave_the_folder_are_refused_and_nothing_is_left_behind(string entryName)
    {
        var zip = Zip("evil.zip", ("ok.txt", "fine"), (entryName, "bad"));
        var parent = Path.Combine(_root, "staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        Assert.Throws<InvalidDataException>(() => FolderStaging.OpenIn(zip, parent, default));
        Assert.False(File.Exists(Path.Combine(_root, "evil.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(parent));
    }

    [Fact]
    public void A_damaged_archive_is_an_error_not_a_crash()
    {
        var path = Path.Combine(_root, "broken.zip");
        File.WriteAllText(path, "this is not a zip file at all");
        Assert.ThrowsAny<InvalidDataException>(() => FolderStaging.Open(path));
    }

    [Fact]
    public void An_archive_compares_with_a_folder_through_the_normal_engine()
    {
        var zip = Zip("v1.nupkg", ("lib/a.txt", "same"), ("lib/b.txt", "old"), ("gone.txt", "x"));
        var folder = Path.Combine(_root, "v2");
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        File.WriteAllText(Path.Combine(folder, "lib", "a.txt"), "same");
        File.WriteAllText(Path.Combine(folder, "lib", "b.txt"), "new");
        File.WriteAllText(Path.Combine(folder, "added.txt"), "y");

        using var left = FolderStaging.Open(zip);
        var result = FolderComparer.Compare(left.Path, folder, new FolderCompareOptions());
        var status = result.Items.Where(i => i.Kind == FolderItemKind.File).ToDictionary(i => i.RelativePath, i => i.Status);
        Assert.Equal(FolderCompareStatus.Identical, status["lib/a.txt"]);
        Assert.Equal(FolderCompareStatus.Different, status["lib/b.txt"]);
        Assert.Equal(FolderCompareStatus.LeftOnly, status["gone.txt"]);
        Assert.Equal(FolderCompareStatus.RightOnly, status["added.txt"]);
    }

    [Fact]
    public async Task A_git_revision_of_a_folder_is_unpacked_and_removed_on_dispose()
    {
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, "app"));
        try
        {
            await Git(repo, "init");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            Assert.Skip("git is not on PATH.");
        }

        await Git(repo, "config", "user.name", "Test");
        await Git(repo, "config", "user.email", "t@example.invalid");
        await Git(repo, "config", "commit.gpgsign", "false");
        File.WriteAllText(Path.Combine(repo, "app", "a.txt"), "one");
        File.WriteAllText(Path.Combine(repo, "top.txt"), "top");
        await Git(repo, "add", ".");
        await Git(repo, "commit", "-m", "first");
        File.WriteAllText(Path.Combine(repo, "app", "a.txt"), "two");

        var folder = Path.Combine(repo, "app");
        string path;
        using (var staged = await FolderStaging.OpenRevisionAsync(folder, "HEAD"))
        {
            path = staged.Path;
            Assert.Equal(folder + "@HEAD", staged.Label);
            Assert.Equal("one", File.ReadAllText(Path.Combine(path, "a.txt")));
            Assert.False(File.Exists(Path.Combine(path, "top.txt")));
            var result = FolderComparer.Compare(staged.Path, folder, new FolderCompareOptions());
            Assert.Equal(FolderCompareStatus.Different, result.Items.Single(i => i.RelativePath == "a.txt").Status);
        }

        Assert.False(Directory.Exists(path));

        using (var whole = await FolderStaging.OpenRevisionAsync(repo, "HEAD"))
        {
            Assert.True(File.Exists(Path.Combine(whole.Path, "top.txt")));
        }

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => FolderStaging.OpenRevisionAsync(Path.Combine(repo, "app", "nothing"), "HEAD"));
        await Assert.ThrowsAsync<GitException>(() => FolderStaging.OpenRevisionAsync(folder, "no-such-revision"));
        await Assert.ThrowsAsync<ArgumentException>(() => FolderStaging.OpenRevisionAsync(folder, "--output=x"));
    }

    private static async Task Git(string directory, params string[] args)
    {
        var result = await new DiffRapid.Core.VersionControl.ProcessRunner().RunAsync("git", directory, args, default);
        Assert.True(result.ExitCode == 0, result.Error);
    }

    [Fact]
    public void The_command_line_compares_an_archive_with_a_folder()
    {
        var zip = Zip("old.zip", ("a.txt", "old"), ("keep.txt", "k"));
        var folder = Path.Combine(_root, "now");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "new");
        File.WriteAllText(Path.Combine(folder, "keep.txt"), "k");

        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { typeof(DiffRapid.Cli.Program).Assembly.Location, "dir", zip, folder })
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30000));
        Task.WaitAll(output, error);
        Assert.Equal(1, process.ExitCode);
        Assert.Contains("M  a.txt", output.Result);
        Assert.DoesNotContain("keep.txt", output.Result);
        Assert.DoesNotContain("DiffRapid-", output.Result + error.Result);
    }

    [Fact]
    public async Task A_revision_is_staged_without_running_the_repository_filters()
    {
        var repo = Path.Combine(_root, "filtered");
        Directory.CreateDirectory(repo);
        try
        {
            await Git(repo, "init");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            Assert.Skip("git is not on PATH.");
        }

        var marker = Path.Combine(_root, "filter-ran.txt").Replace((char)92, '/');
        await Git(repo, "config", "user.name", "Test");
        await Git(repo, "config", "user.email", "t@example.invalid");
        await Git(repo, "config", "commit.gpgsign", "false");
        await Git(repo, "config", "filter.spy.smudge", "echo ran > \"" + marker + "\" && cat");
        File.WriteAllText(Path.Combine(repo, ".gitattributes"), "*.txt filter=spy\n");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "one");
        await Git(repo, "add", ".");
        await Git(repo, "-c", "filter.spy.clean=cat", "commit", "-m", "first");

        using var staged = await FolderStaging.OpenRevisionAsync(repo, "HEAD");
        Assert.Equal("one", File.ReadAllText(Path.Combine(staged.Path, "a.txt")));
        Assert.False(File.Exists(marker), "the smudge filter ran");
    }

    [Fact]
    public void Entries_that_differ_only_in_case_are_refused()
    {
        var zip = Zip("case.zip", ("Config.ini", "a"), ("config.ini", "b"));
        Assert.Throws<InvalidDataException>(() => { using var _ = FolderStaging.Open(zip); });
    }

    [Theory]
    [InlineData("NUL.txt")]
    [InlineData("dir/con")]
    [InlineData("policy.txt.")]
    [InlineData("name ")]
    public void Names_windows_would_rewrite_or_treat_as_devices_are_refused(string entry)
    {
        var zip = Zip("names.zip", (entry, "x"));
        Assert.Throws<InvalidDataException>(() => { using var _ = FolderStaging.Open(zip); });
    }

    [Fact]
    public void An_explicit_empty_folder_entry_is_kept()
    {
        var path = Path.Combine(_root, "dirs.zip");
        using (var stream = File.Create(path))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            archive.CreateEntry("empty/");
            using var writer = new StreamWriter(archive.CreateEntry("a.txt").Open());
            writer.Write("a");
        }

        using var staged = FolderStaging.Open(path);
        Assert.True(Directory.Exists(Path.Combine(staged.Path, "empty")));
    }

    [Fact]
    public void An_archive_whose_central_directory_does_not_end_where_the_end_record_starts_is_refused()
    {
        var path = Zip("bent.zip", ("a.txt", "a"));
        var bytes = File.ReadAllBytes(path);
        // Bump the central directory size in the end record (22 bytes from the end; size at offset 12).
        var end = bytes.Length - 22;
        bytes[end + 12] += 7;
        File.WriteAllBytes(path, bytes);
        Assert.Throws<InvalidDataException>(() => { using var _ = FolderStaging.Open(path); });
    }
}

public class FolderRevisionSpecTests
{
    [Fact]
    public void A_folder_at_a_revision_is_split_but_an_existing_path_is_not()
    {
        var root = Path.Combine(Path.GetTempPath(), "diffrapid-spec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(root + "@odd");
        try
        {
            Assert.True(DiffRapid.Core.Folders.FolderStaging.TrySplitRevision(root + "@HEAD~1", out var folder, out var revision));
            Assert.Equal(root, folder);
            Assert.Equal("HEAD~1", revision);
            Assert.False(DiffRapid.Core.Folders.FolderStaging.TrySplitRevision(root + "@odd", out _, out _));
            Assert.False(DiffRapid.Core.Folders.FolderStaging.TrySplitRevision(root + "@", out _, out _));
            Assert.False(DiffRapid.Core.Folders.FolderStaging.TrySplitRevision(Path.Combine(root, "missing") + "@HEAD", out _, out _));
            Assert.False(DiffRapid.Core.Folders.FolderStaging.TrySplitRevision("", out _, out _));
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(root + "@odd", true);
        }
    }
}
