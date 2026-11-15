using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu validate</c> with a provider <c>claimMapping</c> (add-oidc-sign-in design D4, task 6.1), on the
/// <c>identity</c> fixture of Karu.Extensions.Tests (its extension projects are built through this project's ProjectReferences).</summary>
[Collection(CliCollection.Name)]
public sealed class IdentityValidateTests : IDisposable
{
    readonly List<string> _temps = [];

    const string Lookups = "provider:\n  kind: oidc\n  authority: { setting: \"Identity:Authority\" }\n  clientId: { setting: \"Identity:ClientId\" }\n"
        + "  clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }\n";

    static string Fixture()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Extensions.Tests", "fixtures", "identity");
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
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A temp copy of the fixture (built output included) whose provider names <paramref name="claimMapping"/> (value at 6:17).</summary>
    string Variant(string claimMapping)
    {
        var to = Path.Combine(Path.GetTempPath(), "karu-identity-cli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(to);
        CopyDir(Fixture(), to);
        File.WriteAllText(Path.Combine(to, "infra", "identity.yaml"), Lookups + "  claimMapping: " + claimMapping + "\n");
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

    static void Fails(string expected, (int Code, string Out, string Err) run)
    {
        Assert.Equal(1, run.Code);
        Assert.Empty(run.Err);
        Assert.Equal(["infra/identity.yaml:6:17: error KARU934: " + expected, "1 error(s), 0 warning(s)"], Lines(run.Out));
    }

    [Fact]
    public void The_good_fixture_is_valid()
    {
        var (code, stdout, stderr) = Run("validate", Fixture());
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
        Assert.Empty(stderr);
    }

    [Fact]
    public void A_missing_adapter_class_fails_with_KARU934_at_claimMapping_and_a_suggestion()
    {
        Fails("No class MapGrups deriving from IdentityAdapter is in the extension projects. Did you mean 'MapGroups'?", Run("validate", Variant("MapGrups")));
    }

    [Fact]
    public void Two_adapter_classes_fail_naming_both_projects()
    {
        Fails("Classes named SharedMapper deriving from IdentityAdapter are in Identity.Extensions and Identity2.Extensions; keep one.",
            Run("validate", Variant("SharedMapper")));
    }

    [Theory]
    [InlineData("AbstractMapper")]
    [InlineData("HiddenMapper")]
    [InlineData("NoDefaultConstructorMapper")]
    public void An_abstract_hidden_or_constructorless_class_fails(string name)
    {
        Fails($"{name} must be public and not abstract, with a public parameterless constructor.", Run("validate", Variant(name)));
    }

    [Fact]
    public void A_throwing_constructor_fails_with_its_message()
    {
        Fails("The constructor of ThrowingMapper threw InvalidOperationException: The mapper cannot start.", Run("validate", Variant("ThrowingMapper")));
    }
}
