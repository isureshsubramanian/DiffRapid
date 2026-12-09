using System.Diagnostics;
using System.Text.Json;
using DiffRapid.Core.Folders;

namespace DiffRapid.Core.Tests;

public sealed class FolderSnapshotTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-snap-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_root, "tree");

    public FolderSnapshotTests()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "src"));
        File.WriteAllText(Path.Combine(Folder, "a.txt"), "alpha");
        File.WriteAllText(Path.Combine(Folder, "src", "b.cs"), "bravo");
        File.WriteAllText(Path.Combine(Folder, "keep.md"), "docs");
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void An_unchanged_folder_matches_its_snapshot()
    {
        var snapshot = FolderSnapshot.Create(Folder);
        Assert.Equal(new[] { "a.txt", "keep.md", "src/b.cs" }, snapshot.Entries.Select(e => e.Path));
        var comparison = snapshot.Compare(Folder);
        Assert.True(comparison.AreEqual);
        Assert.Equal(3, comparison.IdenticalCount);
    }

    [Fact]
    public void Changed_removed_and_added_files_are_reported()
    {
        var snapshot = FolderSnapshot.Create(Folder);
        File.WriteAllText(Path.Combine(Folder, "a.txt"), "ALPHA");          // same size, different content
        File.WriteAllText(Path.Combine(Folder, "src", "b.cs"), "bravo!!");  // different size
        File.Delete(Path.Combine(Folder, "keep.md"));
        File.WriteAllText(Path.Combine(Folder, "new.txt"), "x");

        var comparison = snapshot.Compare(Folder);
        Assert.Equal(
            new[]
            {
                ("a.txt", FolderCompareStatus.Different),
                ("keep.md", FolderCompareStatus.LeftOnly),
                ("new.txt", FolderCompareStatus.RightOnly),
                ("src/b.cs", FolderCompareStatus.Different),
            },
            comparison.Changes.Select(c => (c.Path, c.Status)));
        Assert.Equal(0, comparison.IdenticalCount);
    }

    [Fact]
    public void Trusting_times_skips_reading_files_with_equal_size_and_time()
    {
        var snapshot = FolderSnapshot.Create(Folder);
        var file = Path.Combine(Folder, "a.txt");
        var time = File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file, "ALPHA");
        File.SetLastWriteTimeUtc(file, time);
        Assert.False(snapshot.Compare(Folder).AreEqual);
        Assert.True(snapshot.Compare(Folder, trustTimes: true).AreEqual);
    }

    [Fact]
    public void Include_and_exclude_rules_apply_and_noise_folders_are_skipped()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "bin"));
        File.WriteAllText(Path.Combine(Folder, "bin", "x.dll"), "x");
        var all = FolderSnapshot.Create(Folder);
        Assert.DoesNotContain(all.Entries, e => e.Path.StartsWith("bin/"));
        var onlyCs = FolderSnapshot.Create(Folder, new FolderCompareOptions { IncludeFiles = new[] { "*.cs" } });
        Assert.Equal(new[] { "src/b.cs" }, onlyCs.Entries.Select(e => e.Path));
        var noMd = FolderSnapshot.Create(Folder, new FolderCompareOptions { ExcludeFiles = new[] { "*.md" } });
        Assert.DoesNotContain(noMd.Entries, e => e.Path == "keep.md");
    }

    [Fact]
    public void A_saved_snapshot_loads_back_the_same()
    {
        var snapshot = FolderSnapshot.Create(Folder);
        var file = Path.Combine(_root, "s.json");
        snapshot.Save(file);
        var loaded = FolderSnapshot.Load(file);
        Assert.Equal(snapshot.Entries, loaded.Entries);
        Assert.Equal(snapshot.Label, loaded.Label);
        Assert.True(loaded.Compare(Folder).AreEqual);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"version\":99,\"files\":[]}")]
    [InlineData("{\"version\":1,\"files\":[{\"path\":\"../x\",\"size\":1,\"modifiedUtc\":\"2020-01-01T00:00:00Z\",\"hash\":\"00\"}]}")]
    [InlineData("{\"version\":1,\"files\":[{\"path\":\"a\"}]}")]
    public void A_file_that_is_not_a_snapshot_is_refused(string text)
    {
        var file = Path.Combine(_root, "bad.json");
        File.WriteAllText(file, text);
        Assert.Throws<InvalidDataException>(() => FolderSnapshot.Load(file));
    }

    [Fact]
    public void A_missing_folder_is_an_error()
    {
        Assert.Throws<DirectoryNotFoundException>(() => FolderSnapshot.Create(Path.Combine(_root, "nope")));
    }

    private (int Code, string Output) Cli(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(DiffRapid.Cli.Program).Assembly.Location);
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30000));
        Task.WaitAll(output, error);
        return (process.ExitCode, output.Result + error.Result);
    }

    [Fact]
    public void The_command_line_creates_and_compares_a_snapshot()
    {
        var file = Path.Combine(_root, "cli.json");
        var created = Cli("snapshot", "create", Folder, "-o", file);
        Assert.Equal(0, created.Code);
        Assert.True(File.Exists(file));
        Assert.Equal(0, Cli("snapshot", "compare", file, Folder).Code);

        File.WriteAllText(Path.Combine(Folder, "a.txt"), "ALPHA");
        var changed = Cli("snapshot", "compare", file, Folder);
        Assert.Equal(1, changed.Code);
        Assert.Contains("M  a.txt", changed.Output);

        using var json = JsonDocument.Parse(Cli("snapshot", "compare", file, Folder, "--json").Output);
        Assert.False(json.RootElement.GetProperty("identical").GetBoolean());
        Assert.Equal("changed", json.RootElement.GetProperty("changes")[0].GetProperty("status").GetString());

        Assert.Equal(2, Cli("snapshot", "create", Folder).Code);
        Assert.Equal(2, Cli("snapshot", "bogus").Code);
        Assert.Equal(2, Cli("snapshot", "compare", Path.Combine(_root, "missing.json"), Folder).Code);
    }
}

public sealed class FolderSnapshotSafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "diffrapid-snapsafe-" + Guid.NewGuid().ToString("N"));

    public FolderSnapshotSafetyTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void Recorded_files_the_filters_leave_out_are_not_reported_removed()
    {
        File.WriteAllText(Path.Combine(_root, "a.txt"), "a");
        File.WriteAllText(Path.Combine(_root, "b.log"), "b");
        var snapshot = FolderSnapshot.Create(_root);
        var filtered = new FolderCompareOptions { ExcludeFiles = new[] { "*.log" } };
        File.Delete(Path.Combine(_root, "b.log"));
        var comparison = snapshot.Compare(_root, filtered);
        Assert.True(comparison.AreEqual);
        Assert.Equal(1, comparison.IdenticalCount);
    }

    [Fact]
    public void A_snapshot_with_a_huge_ignored_array_is_refused_by_size_not_by_indexing_it()
    {
        var json = new System.Text.StringBuilder("{\"version\":1,\"files\":[],\"x\":[");
        for (var i = 0; i < 1000; i++)
        {
            json.Append("0,");
        }

        json.Append("0]}");
        var snapshot = FolderSnapshot.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json.ToString())));
        Assert.Empty(snapshot.Entries);

        using var endless = new EndlessStream();
        Assert.Throws<InvalidDataException>(() => FolderSnapshot.Read(endless));
    }

    [Fact]
    public void An_empty_file_is_snapshotted_without_being_opened()
    {
        File.WriteAllText(Path.Combine(_root, "empty.txt"), string.Empty);
        var snapshot = FolderSnapshot.Create(_root);
        Assert.Equal("empty.txt", Assert.Single(snapshot.Entries).Path);
        Assert.True(snapshot.Compare(_root).AreEqual);
    }

    [Fact]
    public void The_label_does_not_carry_the_folders_parent_path()
    {
        var snapshot = FolderSnapshot.Create(_root);
        Assert.Equal(Path.GetFileName(_root), snapshot.Label);
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)' ', offset, count);
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
