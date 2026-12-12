using DiffRapid.Cli;
using DiffRapid.Core.Git;
using DiffRapid.Core.VersionControl;
using DiffRapid.Semantic.Changes;

namespace DiffRapid.Core.Tests;

/// <summary>Verifies the change map: projects, references, packages and the public API read from source.</summary>
public sealed class SourceApiTests
{
    private static string[] Names(string code) => SourceApi.Read(code, default).Select(symbol => symbol.Name).ToArray();

    [Fact]
    public void OnlyWhatIsVisibleOutsideTheAssemblyIsListed()
    {
        var names = Names("""
            namespace N;
            public class A
            {
                public void Visible() { }
                protected void Derived() { }
                protected internal void Both() { }
                private protected void Neither() { }
                internal void Inside() { }
                void Hidden() { }
                public class Nested { }
                class HiddenNested { public void Unreachable() { } }
            }
            public sealed class Closed { protected void NotDerivable() { } }
            class Internal { public void Unreachable() { } }
            public interface I { void Member(); }
            public enum E { One, Two }
            """);

        Assert.Equal(
            ["N.A", "N.A.Visible()", "N.A.Derived()", "N.A.Both()", "N.A.Nested", "N.Closed", "N.I", "N.I.Member()", "N.E", "N.E.One", "N.E.Two"],
            names);
    }

    [Fact]
    public void BodiesCommentsAttributesAndAsyncAreNotPartOfTheDeclaration()
    {
        var before = SourceApi.Read("public class A { public Task M(int x) { return null; } public int P { get; private set; } }", default);
        var after = SourceApi.Read("""
            public class A
            {
                // A comment.
                [Obsolete]
                async public Task M( int x ) => await Other(x);

                public int P { get; }
            }
            """, default);

        Assert.Equal(before.Select(symbol => symbol.Declaration), after.Select(symbol => symbol.Declaration));
    }
}

/// <summary>Builds change maps of a real repository.</summary>
// Runs the CLI in-process, which writes to the global Console that other CLI tests capture.
[Collection("Console")]
public sealed class ChangeMapTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ReportsProjectsReferencesPackagesAndApiChanges()
    {
        await CreateRepository();
        Write("Core/Shop.cs", """
            namespace Demo;
            public partial class Shop
            {
                public int Apples(int count) => count;
                public void Added() { }
                private void Secret() { }
            }
            """);

        // Bread moves to another file of the same project.
        Write("Core/Shop.Bakery.cs", """
            namespace Demo;
            public partial class Shop { public int Bread() => 2; }
            """);
        Write("Core/IStore.cs", "namespace Demo; public interface IStore { void Open(); void Close(); }");
        Write("Directory.Packages.props", Packages("13.0.0"));
        Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\Core\Core.csproj" />
                <PackageReference Include="Serilog" Version="4.0.0" />
              </ItemGroup>
            </Project>
            """);
        await Commit("second");

        var map = await new ChangeMapBuilder().BuildAsync(GitRepository.Find(_root)!, "HEAD~1", "HEAD");

        var core = map.Projects.Single(project => project.Name == "Core");
        Assert.Equal(ChangeStatus.Changed, core.Status);
        // Breaking changes first. The moved Bread() is not listed.
        Assert.Equal(
            [
                "Added breaking Demo.IStore.Close()",
                "Changed breaking Demo.Shop.Apples(int)",
                "Removed breaking Demo.Shop.Removed()",
                "Added Demo.Shop.Added()",
            ],
            core.ApiChanges.Select(change => $"{change.Status} {(change.IsBreaking ? "breaking " : "")}{change.Name}"));

        var link = Assert.Single(map.Links);
        Assert.Equal(("App/App.csproj", "Core/Core.csproj", ChangeStatus.Added), (link.From, link.To, link.Status));
        Assert.Equal(
            ["App/App.csproj Serilog Added  4.0.0", "Core/Core.csproj Newtonsoft.Json Changed 12.0.0 13.0.0"],
            map.Packages.Select(p => $"{p.Project} {p.Package} {p.Status} {p.OldVersion} {p.NewVersion}"));
        Assert.Equal(ChangeStatus.Unchanged, map.Projects.Single(project => project.Name == "Other").Status);
        Assert.Empty(map.Notes);
    }

    [Fact]
    public async Task ComparesWithTheWorkingTreeIncludingNewFiles()
    {
        await CreateRepository();
        var builder = new ChangeMapBuilder();
        var repository = GitRepository.Find(_root)!;
        Assert.Equal(0, (await builder.BuildAsync(repository, "HEAD")).ChangedFiles);

        Write("Core/New.cs", "namespace Demo; public class New { }");
        File.Delete(Path.Combine(_root, "Core", "IStore.cs"));
        var map = await builder.BuildAsync(repository, "HEAD");

        Assert.Equal(2, map.ChangedFiles);
        Assert.Equal(
            ["Removed Demo.IStore", "Added Demo.New"],
            map.Projects.Single(project => project.Name == "Core").ApiChanges.Select(c => $"{c.Status} {c.Name}"));
    }

    [Fact]
    public async Task ListsEveryChangedFileAndTheOnesOutsideAnyProject()
    {
        await CreateRepository();
        var builder = new ChangeMapBuilder();
        var repository = GitRepository.Find(_root)!;
        Write("Core/New.cs", "namespace Demo; public class New { }");
        Write("README.md", "# Demo");
        File.Delete(Path.Combine(_root, "Core", "IStore.cs"));

        var map = await builder.BuildAsync(repository, "HEAD");

        Assert.Equal(3, map.ChangedFiles);
        Assert.Equal(
            ["Removed Core/IStore.cs", "Added Core/New.cs", "Added README.md"],
            map.Files.Select(file => $"{file.Status} {file.Path}").OrderBy(text => text.Substring(text.IndexOf(' ') + 1), StringComparer.Ordinal));
        Assert.Null(map.Files.Single(file => file.Path == "README.md").Project);
        Assert.All(map.Files.Where(file => file.Path.StartsWith("Core/")), file => Assert.EndsWith("Core.csproj", file.Project));
    }

    [Fact]
    public async Task CommandExitCodesFollowTheResult()
    {
        await CreateRepository();
        Assert.Equal(0, await Program.Main(["map", "HEAD", "--dir", _root]));
        Write("Core/New.cs", "public class New { }");
        Assert.Equal(1, await Program.Main(["map", "HEAD", "--dir", _root, "--json"]));
        Assert.Equal(2, await Program.Main(["map", "no-such-revision", "--dir", _root]));
        Assert.Equal(2, await Program.Main(["map"]));
    }

    private static string Packages(string version) =>
        $"""<Project><ItemGroup><PackageVersion Include="Newtonsoft.Json" Version="{version}" /></ItemGroup></Project>""";

    private async Task CreateRepository()
    {
        Directory.CreateDirectory(_root);
        try
        {
            await Git("--version");
        }
        catch (IOException)
        {
            Assert.Skip("git is not on PATH.");
        }

        await Git("init");
        await Git("config", "user.name", "Test Author");
        await Git("config", "user.email", "test@example.invalid");
        await Git("config", "commit.gpgsign", "false");
        Write("Directory.Packages.props", Packages("12.0.0"));
        Write("Core/Core.csproj", """<Project><ItemGroup><PackageReference Include="Newtonsoft.Json" /></ItemGroup></Project>""");
        Write("App/App.csproj", "<Project />");
        Write("Other/Other.csproj", "<Project />");
        Write("Core/Shop.cs", """
            namespace Demo;
            public partial class Shop
            {
                public int Apples() => 1;
                public int Bread() => 2;
                public void Removed() { }
            }
            """);
        Write("Core/IStore.cs", "namespace Demo; public interface IStore { void Open(); }");
        await Commit("first");

        // A second commit, so tests can change the return type of Apples(int) against HEAD~1.
        Write("Core/Shop.cs", """
            namespace Demo;
            public partial class Shop
            {
                public long Apples(int count) => count;
                public int Bread() => 2;
                public void Removed() { }
            }
            """);
        await Commit("overload");
    }

    private void Write(string path, string content)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private async Task Commit(string subject)
    {
        await Git("add", "-A");
        await Git("commit", "-m", subject);
    }

    private async Task Git(params string[] arguments)
    {
        var result = await new ProcessRunner().RunAsync("git", _root, arguments, default);
        Assert.True(result.ExitCode == 0, result.Error);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, true);
    }
}
