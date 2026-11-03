using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu validate</c> with extensions (design D11), on the fixture models of Karu.Extensions.Tests (their
/// projects are built through this project's ProjectReferences).</summary>
[Collection(CliCollection.Name)]
public sealed class ExtensionValidateTests : IDisposable
{
    readonly List<string> _temps = [];

    static string Fixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Extensions.Tests", "fixtures");
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    public void Dispose()
    {
        foreach (var t in _temps)
            try { Directory.Delete(t, true); } catch (IOException) { }
    }

    [Fact]
    public void GoodModelIsValid()
    {
        var (code, stdout, stderr) = Run("validate", Path.Combine(Fixtures(), "good"));
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
        Assert.Empty(stderr);
    }

    [Fact]
    public void HandlersModelIsValid()
    {
        // The handlers fixture uses every contract and emits its event (add-handlers-and-events design D4).
        var (code, stdout, stderr) = Run("validate", Path.Combine(Fixtures(), "handlers"));
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
        Assert.Empty(stderr);
    }

    [Fact]
    public void MismatchPrintsEveryDiagnosticInFileAndLineOrder()
    {
        var (code, stdout, _) = Run("validate", Path.Combine(Fixtures(), "mismatch"));
        Assert.Equal(1, code);
        var lines = Lines(stdout);
        Assert.Equal("6 error(s), 0 warning(s)", lines[^1]);
        var diagnostics = lines[..^1];
        Assert.Equal(
        [
            "extensions/Mismatch.Extensions/HasWarranty.cs:9:1: error KARU917: HasWarranty implements contract 'Catalogue.HasWarranty' as a rule, but the model declares it as a calculation",
            "extensions/Mismatch.Extensions/IsPremium.cs:9:1: error KARU918: IsPremium returns decimal, but contract 'Catalogue.IsPremium' declares output bool",
            "extensions/Mismatch.Extensions/IsPremum.cs:9:1: error KARU916: IsPremum implements contract 'Catalogue.IsPremum', which the model does not declare; did you mean 'Catalogue.IsPremium'?",
            "extensions/Mismatch.Extensions/SkuIsUpper.cs:9:1: error KARU920: SkuIsUpper derives from Rule but has no public parameterless constructor",
            "extensions/Mismatch.Extensions/WarrantyHelper.cs:8:1: error KARU920: WarrantyHelper derives from Rule but has no [KaruContract] attribute",
            "features/catalogue/catalogue.app.yaml:14:3: error KARU915: contract 'Catalogue.PremiumNeedsWarranty' (rule) has no implementation in Mismatch.Extensions",
        ], diagnostics);
        Assert.Equal(diagnostics.Order(StringComparer.Ordinal), diagnostics);
        Assert.DoesNotContain("model is valid", stdout);
    }

    [Fact]
    public void ModelErrorsComeFirst()
    {
        // A schema error plus an unbuilt extension project: only the schema error, extensions are not loaded.
        var model = Path.Combine(Path.GetTempPath(), "karu-extcli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(model);
        CopyWithoutBuild(Path.Combine(Fixtures(), "good"), model);
        File.AppendAllText(Path.Combine(model, "features", "catalogue", "catalogue.app.yaml"), "bogus: 1\n");

        var (code, stdout, _) = Run("validate", model);
        Assert.Equal(1, code);
        var lines = Lines(stdout);
        Assert.Contains(lines, l => l.Contains("error KARU201"));
        Assert.DoesNotContain(lines, l => l.Contains("KARU9"));
        Assert.Matches(@"^1 error\(s\), 0 warning\(s\)$", lines[^1]);

        // Without the schema error the unbuilt project is reported.
        File.WriteAllText(Path.Combine(model, "features", "catalogue", "catalogue.app.yaml"),
            File.ReadAllText(Path.Combine(model, "features", "catalogue", "catalogue.app.yaml")).Replace("bogus: 1\n", ""));
        (code, stdout, _) = Run("validate", model);
        Assert.Equal(1, code);
        Assert.Equal("extensions/Good.Extensions/Good.Extensions.csproj:1:1: error KARU912: extension project Good.Extensions is not built " +
                     "(no bin/Debug or bin/Release net10.0 Good.Extensions.dll); run dotnet build extensions/Good.Extensions", Lines(stdout)[0]);
    }

    static void CopyWithoutBuild(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from))
            if (Path.GetFileName(d) is not ("bin" or "obj")) CopyWithoutBuild(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
