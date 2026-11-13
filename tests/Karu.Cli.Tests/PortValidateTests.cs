using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu validate</c> with port bindings (add-connector-ports design D7, task 5.3), on the <c>ports</c> fixture of
/// Karu.Extensions.Tests (its extension project is built through this project's ProjectReference).</summary>
[Collection(CliCollection.Name)]
public sealed class PortValidateTests : IDisposable
{
    readonly List<string> _temps = [];

    static string Fixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Extensions.Tests", "fixtures");
    }

    static string Ports() => Path.Combine(Fixtures(), "ports");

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
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A temp copy of the fixture (built output included) whose binding file is <paramref name="connectors"/>.</summary>
    string Variant(string connectors)
    {
        var to = Path.Combine(Path.GetTempPath(), "karu-ports-cli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(to);
        CopyDir(Ports(), to);
        File.WriteAllText(Path.Combine(to, "infra", "connectors.yaml"), connectors);
        return to;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(f));
            File.Copy(f, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(f));
        }
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static string Bind(string adapter, string settings = "") => $"bindings:\n  Customers.TaxRegistry:\n    adapter: {adapter}\n{settings}";

    [Fact]
    public void Validate_without_values_exits_0_with_nothing_set()
    {
        var (code, stdout, stderr) = Run("validate", Ports());
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
        Assert.Empty(stderr);
    }

    [Fact]
    public void A_missing_adapter_fails_with_KARU931_at_the_adapter_value()
    {
        var model = Variant(Bind("FakeTaxRegistri"));
        var (code, stdout, stderr) = Run("validate", model);
        Assert.Equal(1, code);
        Assert.Empty(stderr);
        Assert.Equal(
            ["infra/connectors.yaml:3:14: error KARU931: No class 'FakeTaxRegistri' deriving from PortAdapter was found in the extension projects (did you mean 'FakeTaxRegistry'?).",
             "1 error(s), 0 warning(s)"],
            Lines(stdout));
    }

    [Fact]
    public void An_abstract_adapter_fails_with_KARU931_and_no_KARU920()
    {
        var (code, stdout, _) = Run("validate", Variant(Bind("AbstractRegistry")));
        Assert.Equal(1, code);
        var lines = Lines(stdout);
        Assert.Equal("infra/connectors.yaml:3:14: error KARU931: AbstractRegistry must be a public, non-abstract class with a public parameterless constructor.", lines[0]);
        Assert.DoesNotContain(lines, l => l.Contains("KARU920") || l.Contains("KARU908"));
    }

    [Fact]
    public void A_missing_setting_fails_at_the_binding_key()
    {
        var (code, stdout, _) = Run("validate", Variant(Bind("NeedsRegionRegistry", "    settings:\n      baseUrl: { setting: \"TaxRegistry:BaseUrl\" }\n")));
        Assert.Equal(1, code);
        Assert.Equal("infra/connectors.yaml:2:3: error KARU931: NeedsRegionRegistry needs the setting 'region'; add it under settings of Customers.TaxRegistry.", Lines(stdout)[0]);
    }

    [Fact]
    public void A_missing_operation_fails_with_KARU932_at_the_class_source()
    {
        var (code, stdout, _) = Run("validate", Variant(Bind("NoLocateRegistry")));
        Assert.Equal(1, code);
        var first = Lines(stdout)[0];
        Assert.Contains("Ports.Extensions/Adapters.cs:", first);
        Assert.EndsWith(": error KARU932: NoLocateRegistry has no method for operation 'Locate' of Customers.TaxRegistry; add public Task<TOut> Locate(TIn input, PortCallContext context).", first);
    }

    [Fact]
    public void A_handler_overriding_neither_Handle_form_fails_with_KARU920()
    {
        var (code, stdout, _) = Run("validate", Path.Combine(Fixtures(), "ports-neither"));
        Assert.Equal(1, code);
        var first = Lines(stdout)[0];
        Assert.Contains("PortsNeither.Extensions/LonelyHandler.cs:", first);
        Assert.EndsWith(": error KARU920: LonelyHandler must override Handle(record, input) or Handle(record, input, context).", first);
    }

    [Fact]
    public void A_model_without_bindings_validates_without_any_port_diagnostic()
    {
        var (code, stdout, _) = Run("validate", Path.Combine(Fixtures(), "channels"));
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
    }
}
