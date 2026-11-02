using System.Runtime.Loader;
using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>The fixture models under <c>fixtures/</c> (their extension projects are built through this project's
/// ProjectReferences) and temp copies of them. A test that changes files works on its own copy and deletes it.</summary>
sealed class Fixture : IDisposable
{
    public static string Root { get; } = FindFixtures();
    public static string Good => Path.Combine(Root, "good");
    public static string Mismatch => Path.Combine(Root, "mismatch");
    public static string Twin => Path.Combine(Root, "twin");

    readonly List<string> _temps = [];

    static string FindFixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found"), "tests", "Karu.Extensions.Tests", "fixtures");
    }

    /// <summary>A temp copy of <paramref name="model"/> (write times kept); <paramref name="withBuild"/> false leaves
    /// out bin/ and obj/.</summary>
    public string Copy(string model, bool withBuild = true)
    {
        var to = Path.Combine(Path.GetTempPath(), "karu-ext-" + Guid.NewGuid().ToString("N"));
        _temps.Add(to);
        CopyDir(model, to, withBuild);
        return to;
    }

    public static void CopyDir(string from, string to, bool withBuild = true)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(f));
            File.Copy(f, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(f));
        }
        foreach (var d in Directory.GetDirectories(from))
            if (withBuild || Path.GetFileName(d) is not ("bin" or "obj"))
                CopyDir(d, Path.Combine(to, Path.GetFileName(d)), withBuild);
    }

    public static (LoadedModel Loaded, AppModel Model) Build(string folder)
    {
        var loaded = ModelLoader.Load(folder);
        Assert.False(loaded.HasErrors, string.Join("\n", loaded.Diagnostics));
        return (loaded, MetamodelBuilder.Build(loaded).Model!);
    }

    public static ExtensionLoadResult Load(string folder)
    {
        var (loaded, model) = Build(folder);
        return ExtensionLoader.Load(loaded, model);
    }

    public static string DebugDll(string model, string project) =>
        Path.Combine(model, "extensions", project, "bin", "Debug", "net10.0", project + ".dll");

    public void Dispose()
    {
        foreach (var t in _temps)
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class DiscoveryTests : IDisposable
{
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task GoodModelLoadsWithoutDiagnosticsAndInvokes()
    {
        var result = Fixture.Load(Fixture.Good);
        Assert.Empty(result.Diagnostics);
        var project = Assert.Single(result.Projects);
        Assert.Equal("Good.Extensions", project.Name);
        Assert.Equal("extensions/Good.Extensions/Good.Extensions.csproj", project.ProjectFile);
        Assert.NotNull(result.Invoker);
        using var doc = JsonDocument.Parse("""{"price":1500.00,"warrantyMonths":6}""");
        var value = await result.Invoker!.InvokeAsync("Catalogue.IsPremium", doc.RootElement);
        Assert.Equal("""{"contract":"Catalogue.IsPremium","kind":"calculation","value":true}""", value.ToJson());
        var rule = await result.Invoker.InvokeAsync("Catalogue.PremiumNeedsWarranty", doc.RootElement);
        Assert.False(rule.Valid);
        Assert.Equal("warrantyMonths", Assert.Single(rule.Errors).Field);
    }

    [Fact]
    public void TestProjectSkipped()
    {
        var model = _fixture.Copy(Fixture.Good);
        var tests = Path.Combine(model, "extensions", "Good.Extensions.Tests");
        Directory.CreateDirectory(tests);
        File.WriteAllText(Path.Combine(tests, "Good.Extensions.Tests.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var diagnostics = new List<Diagnostic>();
        var projects = ExtensionLoader.Discover(model, diagnostics);
        Assert.Equal(["Good.Extensions"], projects.Select(p => p.Name));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void FolderWithoutProjectFileAndStrayFileAreIgnoredWithWarnings()
    {
        var model = _fixture.Copy(Fixture.Good);
        Directory.CreateDirectory(Path.Combine(model, "extensions", "Scratch"));
        File.WriteAllText(Path.Combine(model, "extensions", "Scratch", "Notes.cs"), "");
        File.WriteAllText(Path.Combine(model, "extensions", "notes.txt"), "");
        var result = Fixture.Load(model);
        Assert.Equal(
        [
            "extensions/Scratch:1:1: warning KARU911: extensions/Scratch is ignored: an extension project folder holds Scratch.csproj",
            "extensions/notes.txt:1:1: warning KARU911: extensions/notes.txt is ignored: extensions/ holds project folders only",
        ], result.Diagnostics.Select(d => d.ToString()));
        Assert.Equal(["Good.Extensions"], result.Projects.Select(p => p.Name));
        Assert.NotNull(result.Invoker);
    }

    [Fact]
    public void NotBuilt()
    {
        var model = _fixture.Copy(Fixture.Good, withBuild: false);
        var result = Fixture.Load(model);
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal("extensions/Good.Extensions/Good.Extensions.csproj:1:1: error KARU912: extension project Good.Extensions is not " +
                     "built (no bin/Debug or bin/Release net10.0 Good.Extensions.dll); run dotnet build extensions/Good.Extensions", d.ToString());
        Assert.Null(result.Invoker);
        Assert.Null(Assert.Single(result.Projects).Dll);
    }

    [Fact]
    public void SourcesNewerThanTheBuild()
    {
        var model = _fixture.Copy(Fixture.Good);
        var dll = Fixture.DebugDll(model, "Good.Extensions");
        File.SetLastWriteTimeUtc(Path.Combine(model, "extensions", "Good.Extensions", "IsPremium.cs"), File.GetLastWriteTimeUtc(dll).AddMinutes(1));
        var result = Fixture.Load(model);
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal("extensions/Good.Extensions/Good.Extensions.csproj:1:1: warning KARU913: bin/Debug/net10.0/Good.Extensions.dll is " +
                     "older than IsPremium.cs; run dotnet build extensions/Good.Extensions", d.ToString());
        Assert.NotNull(result.Invoker);
        Assert.Equal(dll, Assert.Single(result.Projects).Dll);
    }

    [Fact]
    public void ReleaseBuildIsNewer()
    {
        var model = _fixture.Copy(Fixture.Good);
        var debug = Fixture.DebugDll(model, "Good.Extensions");
        var releaseDir = Path.Combine(model, "extensions", "Good.Extensions", "bin", "Release", "net10.0");
        Directory.CreateDirectory(releaseDir);
        var release = Path.Combine(releaseDir, "Good.Extensions.dll");
        File.Copy(debug, release);
        File.Copy(Path.ChangeExtension(debug, ".pdb"), Path.ChangeExtension(release, ".pdb"));
        File.SetLastWriteTimeUtc(release, File.GetLastWriteTimeUtc(debug).AddMinutes(1));

        var result = Fixture.Load(model);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(release, Assert.Single(result.Projects).Dll);

        // On a tie Debug wins.
        File.SetLastWriteTimeUtc(release, File.GetLastWriteTimeUtc(debug));
        Assert.Equal(debug, Assert.Single(ExtensionLoader.Discover(model, [])).Dll);
    }

    [Fact]
    public void NotAnAssembly()
    {
        var model = _fixture.Copy(Fixture.Good);
        var dll = Fixture.DebugDll(model, "Good.Extensions");
        File.Delete(Path.ChangeExtension(dll, ".pdb"));
        File.WriteAllBytes(dll, [0x4d, 0x5a, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0xde, 0xad, 0xbe, 0xef]);
        var result = Fixture.Load(model);
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal(Codes.ExtensionLoadFailed, d.Code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(("extensions/Good.Extensions/bin/Debug/net10.0/Good.Extensions.dll", 1, 1), (d.File, d.Line, d.Col));
        Assert.StartsWith("extensions/Good.Extensions/bin/Debug/net10.0/Good.Extensions.dll could not be loaded: ", d.Message);
        Assert.Null(result.Invoker);
    }

    [Fact]
    public void LoadedDllCanBeDeletedAndSharesTheSdk()
    {
        var model = _fixture.Copy(Fixture.Good);
        var dll = Fixture.DebugDll(model, "Good.Extensions");
        var loaded = ExtensionAssemblyLoader.Load(dll);

        // Not locked: exclusive access and deletion work while the assembly is loaded.
        using (new FileStream(dll, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        File.Delete(dll);
        File.Delete(Path.ChangeExtension(dll, ".pdb"));
        Assert.False(File.Exists(dll));

        var rule = loaded.Assembly.GetType("Good.Extensions.PremiumNeedsWarranty", throwOnError: true)!;
        Assert.Same(typeof(Rule), rule.BaseType);
        Assert.True(typeof(IRule).IsAssignableFrom(rule));
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(loaded.Assembly));
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(typeof(Rule).Assembly));
        Assert.Contains(loaded.Types, t => t.FullName == "Good.Extensions.IsPremium");
        Assert.NotNull(loaded.Pdb);
    }

    [Fact]
    public void ModelWithoutExtensionsAndContractsHasNoDiagnostics()
    {
        var model = _fixture.Copy(Fixture.Good, withBuild: false);
        Directory.Delete(Path.Combine(model, "extensions"), true);
        File.WriteAllText(Path.Combine(model, "features", "catalogue", "catalogue.app.yaml"),
            "entities:\n  Brand:\n    fields:\n      name: { type: string, required: true }\n");
        var result = Fixture.Load(model);
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.Projects);
        var invoker = Assert.IsType<InProcessInvoker>(result.Invoker);
        Assert.Empty(invoker.Contracts);
    }

    [Fact]
    public void ContractsWithoutExtensionsFolder()
    {
        var model = _fixture.Copy(Fixture.Good, withBuild: false);
        Directory.Delete(Path.Combine(model, "extensions"), true);
        var result = Fixture.Load(model);
        Assert.Equal(
        [
            "features/catalogue/catalogue.app.yaml:18:3: error KARU915: contract 'Catalogue.IsPremium' (calculation) has no implementation; the model has no extension projects",
            "features/catalogue/catalogue.app.yaml:19:3: error KARU915: contract 'Catalogue.PremiumNeedsWarranty' (rule) has no implementation; the model has no extension projects",
        ], result.Diagnostics.Select(d => d.ToString()));
        Assert.Null(result.Invoker);
    }
}
